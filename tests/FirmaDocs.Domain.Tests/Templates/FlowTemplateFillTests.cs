using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;
using static FirmaDocs.Domain.Tests.Documents.DocumentFactory;
using static FirmaDocs.Domain.Tests.Templates.FlowTemplateTests;

namespace FirmaDocs.Domain.Tests.Templates;

// ADR 0023: the signers sent name the role they take; a role with a fixed signer may be left out or replaced.
public class FlowTemplateFillTests
{
    private static readonly FlowTemplate Template = FlowTemplate.Create(Guid.CreateVersion7(), LaborContract, Client, Now);

    private static readonly NewSigner Worker = Signer("11.111.111-1", "Juan Rojas") with { Role = "Trabajador" };

    [Fact]
    public void Gives_the_templates_order_and_its_signers_each_with_its_role()
    {
        var fill = Template.Fill([Worker]);

        Assert.True(fill.IsValid);
        Assert.Equal(SigningOrder.Sequential, fill.SigningOrder);
        Assert.Equal(["Juan Rojas", "Ana Soto", "Luis Pérez"], fill.Signers.Select(signer => signer.Name));
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], fill.Signers.Select(signer => signer.Role));
    }

    [Fact]
    public void Matches_the_role_whatever_its_case_and_keeps_the_templates_spelling()
    {
        var fill = Template.Fill([Worker with { Role = "TRABAJADOR" }]);

        Assert.True(fill.IsValid);
        Assert.Equal("Trabajador", fill.Signers[0].Role);
    }

    [Fact]
    public void A_signer_sent_for_a_role_with_a_fixed_signer_replaces_it()
    {
        var substitute = Signer("15.555.555-6", "Gerenta subrogante") with { Role = "Gerente" };

        var fill = Template.Fill([substitute, Worker]);

        Assert.True(fill.IsValid);
        Assert.Equal(["Juan Rojas", "Ana Soto", "Gerenta subrogante"], fill.Signers.Select(signer => signer.Name));
    }

    [Fact]
    public void A_role_without_a_fixed_signer_must_be_sent()
    {
        var fill = Template.Fill([]);

        var error = Assert.Single(fill.Errors);
        Assert.Null(error.SignerIndex);
        Assert.Contains("'Trabajador'", error.Message, StringComparison.Ordinal);
        Assert.Empty(fill.Signers);
    }

    [Fact]
    public void A_role_the_template_does_not_have_is_named_with_the_signer()
    {
        var fill = Template.Fill([Worker, Signer("15.555.555-6") with { Role = "Supervisor" }]);

        var error = Assert.Single(fill.Errors);
        Assert.Equal((1, "role"), (error.SignerIndex, error.Field));
        Assert.Contains("Trabajador, RR. HH., Gerente", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_role_cannot_be_taken_twice()
    {
        var fill = Template.Fill([Worker, Signer("15.555.555-6") with { Role = "trabajador" }]);

        var error = Assert.Single(fill.Errors);
        Assert.Equal((1, "role"), (error.SignerIndex, error.Field));
    }

    [Fact]
    public void A_signer_sent_cannot_have_the_RUT_of_a_fixed_signer_who_stays()
    {
        var fill = Template.Fill([Signer("10.000.013-K", "Luis Pérez") with { Role = "Trabajador" }]);

        var error = Assert.Single(fill.Errors);
        Assert.Equal((0, "rut"), (error.SignerIndex, error.Field));
        Assert.Contains("'Gerente'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fixed_signers_RUT_is_free_once_another_signer_replaces_it()
    {
        var manager = Signer("15.555.555-6", "Gerenta subrogante") with { Role = "Gerente" };
        var formerManagerAsWorker = Signer("10.000.013-K", "Luis Pérez") with { Role = "Trabajador" };

        Assert.True(Template.Fill([formerManagerAsWorker, manager]).IsValid);
    }

    [Fact]
    public void A_document_sent_with_it_keeps_the_template_and_each_signers_role()
    {
        var fill = Template.Fill([Worker]);

        var document = Document.Receive(
            Guid.CreateVersion7(), new DocumentDetails("Contrato", null, null, null), fill.SigningOrder, null, fill.Signers, Documents.DocumentFactory.File, Client, Now, Template.Id);

        Assert.Equal(Template.Id, document.TemplateId);
        Assert.Equal(["Trabajador", "RR. HH.", "Gerente"], InOrder(document).Select(signer => signer.Role));
    }

    [Fact]
    public void A_replacement_takes_the_replaced_signers_role()
    {
        var fill = Template.Fill([Worker]);
        var document = Document.Receive(
            Guid.CreateVersion7(), new DocumentDetails("Contrato", null, null, null), fill.SigningOrder, null, fill.Signers, Documents.DocumentFactory.File, Client, Now, Template.Id);

        var replacement = document.ReplaceSigner(InOrder(document)[1].Id, Signer("15.555.555-6", "Jefa de RR. HH."), Client, Now);

        Assert.Equal("RR. HH.", replacement.Role);
    }
}
