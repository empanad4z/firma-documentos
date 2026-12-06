using System.Text.Json;

namespace FirmaDocs.Api.Documents;

/// <summary>
/// The "document" part of POST /documents, as JSON. Every field is read as sent, without converting it, so the
/// validator can answer each wrong field by name (ADR 0011).
/// </summary>
/// <param name="SigningOrder">SEQUENTIAL or PARALLEL; not sent with a template, which gives it.</param>
/// <param name="ExpiresAt">ISO 8601 with a time zone, e.g. 2026-12-31T23:59:00-03:00.</param>
/// <param name="TemplateId">One of the client's flow templates: it gives the order and the roles (ADR 0023).</param>
public sealed record DocumentRequest(
    string? Title,
    string? Description,
    string? DocumentType,
    JsonElement? Metadata,
    string? SigningOrder,
    string? ExpiresAt,
    IReadOnlyList<SignerRequest>? Signers,
    string? TemplateId = null);

/// <param name="Position">Signing order, from 1. Required in SEQUENTIAL; in PARALLEL, all or none. Not sent with a template.</param>
/// <param name="Role">The signer's place in the flow. With a template, the role it takes; otherwise an optional label.</param>
public sealed record SignerRequest(string? Rut, string? Name, string? Email, int? Position, string? Role = null);
