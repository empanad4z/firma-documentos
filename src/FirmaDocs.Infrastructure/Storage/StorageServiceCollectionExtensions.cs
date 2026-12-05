using FirmaDocs.Application.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Storage;

public static class StorageServiceCollectionExtensions
{
    /// <summary>Stores the PDFs under Storage:Root, a volume shared by the API and the worker (ADR 0013).</summary>
    public static IServiceCollection AddLocalFileStorage(this IServiceCollection services)
    {
        services.AddOptions<StorageOptions>()
            .BindConfiguration(StorageOptions.SectionName)
            .Validate(options => Path.IsPathRooted(options.Root), "Storage:Root must be an absolute path.")
            .ValidateOnStart();

        services.AddSingleton<IDocumentStorage, LocalFileStorage>();
        return services;
    }
}
