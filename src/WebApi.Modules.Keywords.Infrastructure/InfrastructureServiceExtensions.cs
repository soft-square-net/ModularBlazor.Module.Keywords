using System.Net.Http.Headers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Keywords.Core.Interfaces;
using soft.square.net.WebApi.Modules.Keywords.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Keywords.Infrastructure.Lookups;

namespace soft.square.net.WebApi.Modules.Keywords.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's data access, in the module's own container: the tenant DbContext, and through it
    /// <c>IRepository&lt;T&gt;</c> / <c>IReadRepository&lt;T&gt;</c> for every aggregate root (Concept) and the
    /// domain event dispatcher. The connection comes from the tenant, so there is no connection string here.
    /// Also the <c>sameAs</c> lookup (<see cref="WikidataSameAsLookup"/>): its HttpClient, with the generic
    /// User-Agent, and the memory cache that keeps its answers.
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration settings)
    {
        services.AddTenantDbContext<KeywordsDbContext>();

        services.Configure<SameAsLookupOptions>(settings.GetSection(SameAsLookupOptions.Section));
        services.AddMemoryCache();
        services.AddHttpClient(WikidataSameAsLookup.ClientName)
            .ConfigureHttpClient((sp, http) =>
            {
                var options = sp.GetRequiredService<IOptions<SameAsLookupOptions>>().Value;
                http.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds) + 5); // the lookup's own limit comes first
                http.DefaultRequestHeaders.Remove("User-Agent");
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", options.UserAgent);
                http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });
        services.AddSingleton<ISameAsLookup, WikidataSameAsLookup>();
        return services;
    }
}
