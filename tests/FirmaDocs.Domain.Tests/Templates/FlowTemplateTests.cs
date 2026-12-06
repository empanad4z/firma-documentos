using FirmaDocs.Domain.Actors;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;

namespace FirmaDocs.Domain.Tests.Templates;

// ADR 0023: a template is the signing order and its roles in order, each with an optional fixed signer.
public class FlowTemplateTests
{
    public static readonly TemplateDefinition LaborContract = new(
        "Contrato laboral",
        SigningOrder.Sequential,
        [
            new TemplateRole("Trabajador"),
            new TemplateRole("RR. HH.", Signer("12.345.678-5", "Ana Soto")),
            new TemplateRole("Gerente", Signer("10.000.013-K", "Luis Pérez")),
        ]);

    [Fact]
    public void Keeps_the_definition_owned_by_the_client_that_created_it()
    {
        var template = FlowTemplate.Create(Guid.CreateVersion7(), LaborContract, Client, Now);

        Assert.Equal(Client.Id, template.ClientId);
        Assert.Equal("Contrato laboral", template.Name);
        Assert.Equal(SigningOrder.Sequential, template.SigningOrder);
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], template.Roles.Select(role => role.Name));
        Assert.Null(template.Roles[0].Signer);
        Assert.Equal("Ana Soto", template.Roles[1].Signer!.Name);
        Assert.Equal(Now, template.CreatedAt);
        Assert.Equal(Now, template.UpdatedAt);
    }

    [Fact]
    public void Only_a_client_can_create_one() =>
        Assert.Throws<ArgumentException>(() => FlowTemplate.Create(Guid.CreateVersion7(), LaborContract, SupportPerson, Now));

    [Fact]
    public void Has_between_one_role_and_as_many_as_a_document_has_signers()
    {
        var tooMany = Enumerable.Range(1, FlowTemplate.MaxRoles + 1).Select(number => new TemplateRole($"Rol {number}")).ToList();

        Assert.Throws<ArgumentException>(() => Create(LaborContract with { Roles = [] }));
        Assert.Equal(FlowTemplate.MaxRoles, Create(LaborContract with { Roles = tooMany[..FlowTemplate.MaxRoles] }).Roles.Count);
        Assert.Throws<ArgumentException>(() => Create(LaborContract with { Roles = tooMany }));
    }

    [Fact]
    public void A_role_name_cannot_repeat_whatever_its_case() =>
        Assert.Throws<ArgumentException>(() =>
            Create(LaborContract with { Roles = [new TemplateRole("Gerente"), new TemplateRole("GERENTE")] }));

    [Fact]
    public void A_RUT_cannot_be_the_fixed_signer_of_two_roles() =>
        Assert.Throws<ArgumentException>(() => Create(LaborContract with
        {
            Roles = [new TemplateRole("RR. HH.", Signer("12.345.678-5")), new TemplateRole("Gerente", Signer("12345678-5"))],
        }));

    [Fact]
    public void Names_longer_than_their_limit_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(LaborContract with { Name = new string('a', FlowTemplate.NameMaxLength + 1) }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Create(LaborContract with { Roles = [new TemplateRole(new string('a', FlowTemplate.RoleNameMaxLength + 1))] }));
    }

    [Fact]
    public void Replacing_changes_the_whole_definition_and_keeps_when_it_was_created()
    {
        var template = Create(LaborContract);
        var later = Now.AddHours(1);

        template.Replace(new TemplateDefinition("Anexo", SigningOrder.Parallel, [new TemplateRole("Directora")]), Client, later);

        Assert.Equal("Anexo", template.Name);
        Assert.Equal(SigningOrder.Parallel, template.SigningOrder);
        Assert.Equal(["Directora"], template.Roles.Select(role => role.Name));
        Assert.Equal(Now, template.CreatedAt);
        Assert.Equal(later, template.UpdatedAt);
    }

    [Fact]
    public void Only_its_client_can_replace_it() =>
        Assert.Throws<ArgumentException>(() => Create(LaborContract).Replace(LaborContract, OtherClient, Now));

    private static FlowTemplate Create(TemplateDefinition definition) =>
        FlowTemplate.Create(Guid.CreateVersion7(), definition, Client, Now);
}
