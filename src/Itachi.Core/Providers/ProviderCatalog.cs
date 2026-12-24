using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Itachi.Core.Providers;

/// <summary>Provider metadata. Secrets are deliberately stored outside this catalogue.</summary>
public sealed record ProviderDefinition(
    string Id,
    string DisplayName,
    Uri? DefaultBaseUri,
    ProviderProtocol Protocol,
    bool SupportsModelDiscovery);

public enum ProviderProtocol
{
    OpenAiCompatible,
    AnthropicMessages,
    Gemini
}

/// <summary>
/// Abstraction implemented by the platform's protected credential vault (for example Windows Credential Manager/DPAPI).
/// Implementations must never persist plaintext secrets in settings files or logs.
/// </summary>
public interface IProviderSecretStore
{
    Task SaveAsync(string providerId, string accountId, string secret, CancellationToken cancellationToken = default);
    Task<string?> GetAsync(string providerId, string accountId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string providerId, string accountId, CancellationToken cancellationToken = default);
}

public sealed record ProviderAccount(string ProviderId, string AccountId, string DisplayName, Uri? BaseUri, string? DefaultModel);
public sealed record DiscoveredModel(string Id, string? DisplayName = null, string? OwnedBy = null);

/// <summary>
/// Catalogue and model discovery for common hosted and self-hosted AI endpoints.
/// API credentials are fetched from IProviderSecretStore only when a request is made.
/// </summary>
public sealed class ProviderCatalog(HttpClient http, IProviderSecretStore secrets)
{
    private static readonly IReadOnlyDictionary<string, ProviderDefinition> Definitions =
        new Dictionary<string, ProviderDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["openai"] = new("openai", "OpenAI", new Uri("https://api.openai.com/v1/"), ProviderProtocol.OpenAiCompatible, true),
            ["openrouter"] = new("openrouter", "OpenRouter", new Uri("https://openrouter.ai/api/v1/"), ProviderProtocol.OpenAiCompatible, true),
            ["groq"] = new("groq", "Groq", new Uri("https://api.groq.com/openai/v1/"), ProviderProtocol.OpenAiCompatible, true),
            ["ollama"] = new("ollama", "Ollama (local)", new Uri("http://127.0.0.1:11434/v1/"), ProviderProtocol.OpenAiCompatible, true),
            ["lmstudio"] = new("lmstudio", "LM Studio (local)", new Uri("http://127.0.0.1:1234/v1/"), ProviderProtocol.OpenAiCompatible, true),
            ["custom-openai"] = new("custom-openai", "Custom OpenAI-compatible", null, ProviderProtocol.OpenAiCompatible, true),
            ["anthropic"] = new("anthropic", "Anthropic Claude", new Uri("https://api.anthropic.com/v1/"), ProviderProtocol.AnthropicMessages, false),
            ["gemini"] = new("gemini", "Google Gemini", new Uri("https://generativelanguage.googleapis.com/v1beta/"), ProviderProtocol.Gemini, false)
        };

    public IReadOnlyCollection<ProviderDefinition> All => Definitions.Values.ToArray();

    public ProviderDefinition Get(string providerId) =>
        Definitions.TryGetValue(providerId, out var value)
            ? value
            : throw new ArgumentException("Unknown provider id.", nameof(providerId));

    public async Task<IReadOnlyList<DiscoveredModel>> DiscoverModelsAsync(
        ProviderAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        var definition = Get(account.ProviderId);
        if (!definition.SupportsModelDiscovery)
            throw new NotSupportedException("Use the provider's curated model list for this API protocol.");

        var baseUri = account.BaseUri ?? definition.DefaultBaseUri
            ?? throw new InvalidOperationException("A base URL is required for this provider account.");
        ValidateBaseUri(baseUri);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(EnsureTrailingSlash(baseUri), "models"));
        var secret = await secrets.GetAsync(account.ProviderId, account.AccountId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(secret))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("The endpoint did not return an OpenAI-compatible models list.");

        var models = new List<DiscoveredModel>();
        foreach (var item in data.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
                continue;
            var modelId = id.GetString();
            if (string.IsNullOrWhiteSpace(modelId)) continue;
            string? owner = item.TryGetProperty("owned_by", out var owned) && owned.ValueKind == JsonValueKind.String
                ? owned.GetString() : null;
            models.Add(new(modelId, modelId, owner));
        }
        return models.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task SaveApiKeyAsync(string providerId, string accountId, string apiKey, CancellationToken cancellationToken = default)
    {
        _ = Get(providerId);
        ValidateAccountId(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return secrets.SaveAsync(providerId, accountId, apiKey.Trim(), cancellationToken);
    }

    public Task<string?> GetApiKeyAsync(string providerId, string accountId, CancellationToken cancellationToken = default)
    {
        _ = Get(providerId);
        ValidateAccountId(accountId);
        return secrets.GetAsync(providerId, accountId, cancellationToken);
    }

    public Task RemoveApiKeyAsync(string providerId, string accountId, CancellationToken cancellationToken = default)
    {
        _ = Get(providerId);
        ValidateAccountId(accountId);
        return secrets.DeleteAsync(providerId, accountId, cancellationToken);
    }

    private static void ValidateAccountId(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        if (accountId.Length > 80 || accountId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw new ArgumentException("Account id may contain only letters, digits, hyphens and underscores.", nameof(accountId));
    }

    private static Uri EnsureTrailingSlash(Uri uri) =>
        uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");

    private static void ValidateBaseUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttps &&
            !(uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)))
            throw new ArgumentException("Provider URLs must use HTTPS; HTTP is allowed only for loopback local model servers.");
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Do not put credentials in provider URLs.");
    }
}
