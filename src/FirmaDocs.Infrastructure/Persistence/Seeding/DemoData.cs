namespace FirmaDocs.Infrastructure.Persistence.Seeding;

/// <summary>Fixed identities of the demo clients and support agents, so the seed can tell what already exists.</summary>
public static class DemoData
{
    public static readonly Guid ClientAId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid ClientBId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid Support1Id = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid Support2Id = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public const string ClientAName = "Empresa Demo A";
    public const string ClientBName = "Empresa Demo B";
    public const string Support1Name = "Soporte Demo 1";
    public const string Support2Name = "Soporte Demo 2";
    public const string Support1Email = "soporte1@firmadocs.example";
    public const string Support2Email = "soporte2@firmadocs.example";
}
