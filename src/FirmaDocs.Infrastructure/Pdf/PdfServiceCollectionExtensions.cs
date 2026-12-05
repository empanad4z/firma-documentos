using FirmaDocs.Application.Documents;
using FirmaDocs.Application.Signing;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Pdf;

public static class PdfServiceCollectionExtensions
{
    /// <summary>Checks PDFs with PdfPig (ADR 0014). Only the worker needs it: the API never interprets a PDF.</summary>
    public static IServiceCollection AddPdfInspector(this IServiceCollection services) =>
        services.AddSingleton<IPdfInspector, PdfPigInspector>();

    /// <summary>Builds the signed copy with PdfPig (ADR 0014). Only the worker needs it.</summary>
    public static IServiceCollection AddSignedCopyGenerator(this IServiceCollection services) =>
        services.AddSingleton<ISignedCopyGenerator, PdfPigSignedCopyGenerator>();
}
