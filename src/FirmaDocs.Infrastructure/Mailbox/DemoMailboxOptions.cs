namespace FirmaDocs.Infrastructure.Mailbox;

/// <summary>Bound from the "DemoMailbox" section, e.g. DemoMailbox__Enabled. Off by default: only the demo compose turns it on.</summary>
public sealed class DemoMailboxOptions
{
    public const string SectionName = "DemoMailbox";

    /// <summary>Whether invitations are stored, with their tokens in clear, and GET /demo/mailbox exists.</summary>
    public bool Enabled { get; set; }
}
