using FirmaDocs.Application.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Pdf;

public static class PdfServiceCollectionExtensions
{
    /// <summary>Checks PDFs with PdfPig (ADR 0014). Only the worker needs it: the API never interprets a PDF.</summary>
    public static IServiceCollection AddPdfInspector(this IServiceCollection services) =>
        services.AddSingleton<IPdfInspector, PdfPigInspector>();
}
