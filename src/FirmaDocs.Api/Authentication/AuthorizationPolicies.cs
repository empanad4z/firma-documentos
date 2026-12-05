namespace FirmaDocs.Api.Authentication;

/// <summary>One policy per actor group of routes (ADR 0011). A valid key without the role answers 403 (ADR 0007).</summary>
public static class AuthorizationPolicies
{
    public const string Client = "Client";
    public const string Support = "Support";
    public const string Signer = "Signer";
}
