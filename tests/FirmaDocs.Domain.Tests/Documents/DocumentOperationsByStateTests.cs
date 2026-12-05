using System.Text.Json;
using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Documents;

// docs/estados.md, "Operaciones permitidas por estado": every operation in every state, 409 where the table says it is
// not allowed. The test reads the table from the document itself, so the table and the aggregate cannot drift apart.
// Each document is reached through its operations and comes with a signer who could act if the state allowed it, so
// a refusal here comes from the document's state, not from the signer's or the date.
public class DocumentOperationsByStateTests
{
    public enum Operation
    {
        Update,
        Delete,
        Cancel,
        ReplaceSigner,
        IssueSignerToken,
        Sign,
        Reject,
        Retry,
        Expire,
        DownloadSignedCopy,
    }

    private static readonly DateTimeOffset ExpiresAt = Now.AddHours(1);

    // After every step that builds the documents, and before their expiration date.
    private static readonly DateTimeOffset At = Now.AddMinutes(2);

    // The table's columns. Consultar and Descargar the original are allowed in every state and are not the aggregate's.
    private static readonly Dictionary<string, Operation[]> Columns = new()
    {
        ["Consultar"] = [],
        ["Descargar"] = [],
        ["Actualizar"] = [Operation.Update],
        ["Eliminar"] = [Operation.Delete],
        ["Cancelar"] = [Operation.Cancel],
        ["Reemplazar firmante"] = [Operation.ReplaceSigner],
        ["Emitir token"] = [Operation.IssueSignerToken],
        ["Firmar / Rechazar"] = [Operation.Sign, Operation.Reject],
        ["Reintentar"] = [Operation.Retry],
    };

    // Not columns of the table: expiring follows "Transiciones" and the signed copy, note 6.
    private static readonly Dictionary<Operation, DocumentStatus[]> OutsideTheTable = new()
    {
        [Operation.Expire] = [DocumentStatus.Received, DocumentStatus.InProgress],
        [Operation.DownloadSignedCopy] = [DocumentStatus.Completed],
    };

    public static TheoryData<DocumentStatus, Operation, bool> Cases()
    {
        var table = ReadTable();
        var cases = new TheoryData<DocumentStatus, Operation, bool>();
        foreach (var status in Enum.GetValues<DocumentStatus>())
        {
            foreach (var operation in Enum.GetValues<Operation>())
            {
                cases.Add(
                    status,
                    operation,
                    OutsideTheTable.TryGetValue(operation, out var states) ? states.Contains(status) : table[(status, operation)]);
            }
        }

        return cases;
    }

    [Fact]
    public void The_table_has_one_row_per_state_and_covers_every_operation_of_its_columns()
    {
        var table = ReadTable();

        Assert.Equal(
            Enum.GetValues<DocumentStatus>().Length * Columns.Values.Sum(operations => operations.Length),
            table.Count);
        Assert.All(
            Enum.GetValues<DocumentStatus>(),
            status => Assert.All(
                Columns.Values.SelectMany(operations => operations),
                operation => Assert.True(table.ContainsKey((status, operation)), $"No cell for {operation} in {status}.")));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_state_allows_only_its_operations(DocumentStatus status, Operation operation, bool allowed)
    {
        var (document, signer) = InState(status);
        Assert.Equal(status, document.Status);
        var version = document.Version;

        var error = Record.Exception(() => Run(operation, document, signer));

        if (allowed)
        {
            // Each event keeps the version it leaves, one after the other: its place in the history.
            Assert.Null(error);
            Assert.Equal(Enumerable.Range(version + 1, document.Version - version), document.Events.Select(change => change.Version));
            return;
        }

        // Expiring is the system's periodic check, which skips the document instead of answering 409.
        if (operation == Operation.Expire)
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.Equal(DocumentErrorCodes.InvalidState, Assert.IsType<DomainException>(error).Code);
        }

        Assert.Equal(status, document.Status);
        Assert.Equal(version, document.Version);
        Assert.Empty(document.Events);
    }

    private static void Run(Operation operation, Document document, Signer signer)
    {
        switch (operation)
        {
            case Operation.Update:
                document.Update(new DocumentDetails("Contrato indefinido", null, null, null), Client, At);
                break;
            case Operation.Delete:
                document.Delete(Client, At);
                break;
            case Operation.Cancel:
                document.Cancel(Client, At);
                break;
            case Operation.ReplaceSigner:
                document.ReplaceSigner(signer.Id, DocumentFactory.Signer("15.555.555-6", "Jefa de RR. HH."), Client, At);
                break;
            case Operation.IssueSignerToken:
                document.IssueSignerToken(signer.Id, new byte[Domain.Documents.Signer.TokenHashLength], At.AddDays(1), Client, At);
                break;
            case Operation.Sign:
                document.Sign(signer.Id, ActorOf(signer), At);
                break;
            case Operation.Reject:
                document.Reject(signer.Id, "No corresponde.", ActorOf(signer), At);
                break;
            case Operation.Retry:
                document.Retry(SupportPerson, At);
                break;
            case Operation.Expire:
                // Once the date passed, which is when the periodic check looks at the document.
                document.Expire(Actor.System, ExpiresAt);
                break;
            case Operation.DownloadSignedCopy:
                document.RequireSignedCopy();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operation), operation, null);
        }
    }

    /// <summary>A document in the state, expiring at <see cref="ExpiresAt"/>, and a signer still in WAITING or PENDING when one is left.</summary>
    private static (Document Document, Signer Signer) InState(DocumentStatus status)
    {
        var at = Now.AddSeconds(30);
        Document document;
        switch (status)
        {
            case DocumentStatus.Received:
                document = Receive(expiresAt: ExpiresAt);
                break;
            case DocumentStatus.InProgress:
                document = Prepared(SigningOrder.Parallel, ExpiresAt);
                break;
            case DocumentStatus.Completed:
                document = Prepared(SigningOrder.Parallel, ExpiresAt, [DocumentFactory.Signer("11.111.111-1")]);
                Apply(document, SignAt(document, 0, at), at);
                break;
            case DocumentStatus.Rejected:
                document = Prepared(SigningOrder.Parallel, ExpiresAt);
                var rejecting = InOrder(document)[0];
                document.Reject(rejecting.Id, "No corresponde.", ActorOf(rejecting), at);
                break;
            case DocumentStatus.Cancelled:
                document = Prepared(SigningOrder.Parallel, ExpiresAt);
                document.Cancel(Client, at);
                break;
            case DocumentStatus.Expired:
                // Its own date already passed; the others' is still ahead.
                document = Prepared(SigningOrder.Parallel, at);
                document.Expire(Actor.System, at);
                break;
            case DocumentStatus.Failed:
                // The first signature failed for the provider, so support can retry it; the second is SIGNING.
                document = SignatureFailed(ExpiresAt);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        document.ClearEvents();
        var signer = InOrder(document).FirstOrDefault(candidate => candidate.Status is SignerStatus.Pending or SignerStatus.Waiting)
            ?? InOrder(document)[0];
        return (document, signer);
    }

    /// <summary>The cells of the table in docs/estados.md: ✓ is allowed, — is not.</summary>
    private static Dictionary<(DocumentStatus, Operation), bool> ReadTable()
    {
        var lines = System.IO.File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "estados.md"));
        var header = Array.FindIndex(lines, line => line.StartsWith("| Estado | Consultar |", StringComparison.Ordinal));
        Assert.True(header >= 0, "docs/estados.md has no table of operations by state.");

        var columns = Cells(lines[header]);
        var statuses = Enum.GetValues<DocumentStatus>()
            .ToDictionary(status => $"`{JsonNamingPolicy.SnakeCaseUpper.ConvertName(status.ToString())}`");
        var table = new Dictionary<(DocumentStatus, Operation), bool>();

        // The header is followed by the |---| line.
        foreach (var row in lines.Skip(header + 2).TakeWhile(line => line.StartsWith('|')))
        {
            var cells = Cells(row);
            Assert.True(statuses.TryGetValue(cells[0], out var status), $"Unknown state in the table: {cells[0]}.");
            for (var i = 1; i < cells.Length; i++)
            {
                Assert.True(Columns.TryGetValue(columns[i], out var operations), $"Unknown column in the table: {columns[i]}.");
                Assert.True(cells[i].StartsWith('✓') || cells[i] == "—", $"Cell '{cells[i]}' of {cells[0]} is neither ✓ nor —.");
                foreach (var operation in operations)
                {
                    table.Add((status, operation), cells[i].StartsWith('✓'));
                }
            }
        }

        return table;
    }

    private static string[] Cells(string row) => [.. row.Trim().Trim('|').Split('|').Select(cell => cell.Trim())];
}
