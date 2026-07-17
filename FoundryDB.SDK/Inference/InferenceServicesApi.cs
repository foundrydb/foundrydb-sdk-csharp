using System.Text.Json;
using FoundryDB.SDK.Models;

namespace FoundryDB.SDK.Inference;

/// <summary>
/// Operations on the customer LoRA fine-tuned adapter registry for managed
/// inference services (an open-weight LLM served by vLLM on a dedicated GPU).
///
/// The flow is two-step: the fine-tuning workflow uploads the adapter artifact
/// to the organisation's Files bucket and calls
/// <see cref="RegisterAdapterAsync"/> to record an uploaded, promotable version,
/// then <see cref="PromoteAdapterAsync"/> downloads the weights, verifies their
/// hash, and hot-loads them into vLLM with no restart. Once active, the service
/// answers to the adapter as <c>foundrydb_managed/&lt;served_model_name&gt;</c>
/// on its OpenAI-compatible endpoint. An adapter never leaves its owning
/// organisation's boundary. This is distinct from the inference proxy plane.
/// </summary>
public class InferenceServicesApi
{
    private readonly FoundryDBClient _client;

    internal InferenceServicesApi(FoundryDBClient client)
    {
        _client = client;
    }

    /// <summary>
    /// Registers an uploaded LoRA fine-tuned adapter version in the serving
    /// registry, making it promotable. Call it after uploading the adapter
    /// artifact (<c>adapter_model.safetensors</c> and <c>adapter_config.json</c>)
    /// to the organisation's Files bucket; <see cref="PromoteAdapterAsync"/>
    /// later binds the version to a GPU and hot-loads it. The row is org-scoped
    /// and unbound (its <see cref="InferenceModelAdapter.InferenceServiceId"/> is
    /// null) until promote, and it enters the registry with status "uploaded".
    /// </summary>
    /// <param name="req">The adapter registration parameters.</param>
    public async Task<InferenceModelAdapter> RegisterAdapterAsync(RegisterInferenceAdapterRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.BaseModelId)) throw new ArgumentException("BaseModelId must not be empty.", nameof(req));
        if (string.IsNullOrWhiteSpace(req.ServedModelName)) throw new ArgumentException("ServedModelName must not be empty.", nameof(req));
        if (req.Version < 1) throw new ArgumentException("Version must be at least 1.", nameof(req));
        if (string.IsNullOrWhiteSpace(req.FilesBucket)) throw new ArgumentException("FilesBucket must not be empty.", nameof(req));
        if (string.IsNullOrWhiteSpace(req.FilesKeyPrefix)) throw new ArgumentException("FilesKeyPrefix must not be empty.", nameof(req));
        if (string.IsNullOrWhiteSpace(req.AdapterSha256)) throw new ArgumentException("AdapterSha256 must not be empty.", nameof(req));

        var orgId = req.OrganizationId ?? _client.Config.OrganizationId;
        var json = await _client.PostAsync("/inference-services/adapters", req, orgId, ct).ConfigureAwait(false);
        return Deserialize<InferenceModelAdapter>(json, "adapter")
            ?? throw new FoundryDBException(200, "Deserialization Error", "Response did not contain an adapter object.");
    }

    /// <summary>
    /// Lists the LoRA fine-tuned adapter versions relevant to the service, newest
    /// first: the versions bound to it (the currently active version plus its
    /// superseded history) together with the organisation's uploaded,
    /// not-yet-promoted versions trained on this service's base model, so a
    /// freshly registered adapter can be promoted from here. An uploaded version
    /// carries status "uploaded" with a null
    /// <see cref="InferenceModelAdapter.InferenceServiceId"/> until it is
    /// promoted; uploaded versions for another base model, organisation, or
    /// service are not listed. Returns an empty list when nothing is bound or
    /// promotable.
    /// </summary>
    /// <param name="serviceId">Inference service UUID.</param>
    public async Task<List<InferenceModelAdapter>> ListAdaptersAsync(string serviceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(serviceId)) throw new ArgumentException("Service ID must not be empty.", nameof(serviceId));

        var json = await _client.GetAsync($"/inference-services/{serviceId}/adapters", orgId: null, ct).ConfigureAwait(false);
        var adapters = new List<InferenceModelAdapter>();

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("adapters", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                var adapter = JsonSerializer.Deserialize<InferenceModelAdapter>(el.GetRawText(), FoundryDBClient.JsonOptions);
                if (adapter is not null) adapters.Add(adapter);
            }
        }

        return adapters;
    }

    /// <summary>
    /// Promotes a LoRA fine-tuned adapter version onto the service's serving GPU:
    /// the platform downloads the adapter weights from Files, verifies their hash,
    /// and hot-loads them into vLLM with no restart. The promoted version becomes
    /// "active" and any previously active version is marked "superseded". Rollback
    /// is achieved through this same method by promoting a prior (superseded)
    /// version, so one call covers both directions. Requires manage-level
    /// authority on the service; the request has no body.
    /// </summary>
    /// <param name="serviceId">Inference service UUID.</param>
    /// <param name="adapterId">LoRA adapter UUID.</param>
    public async Task<InferenceModelAdapter> PromoteAdapterAsync(string serviceId, string adapterId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(serviceId)) throw new ArgumentException("Service ID must not be empty.", nameof(serviceId));
        if (string.IsNullOrWhiteSpace(adapterId)) throw new ArgumentException("Adapter ID must not be empty.", nameof(adapterId));

        var json = await _client.PostAsync($"/inference-services/{serviceId}/adapters/{adapterId}/promote", null, orgId: null, ct).ConfigureAwait(false);
        return Deserialize<InferenceModelAdapter>(json, "adapter")
            ?? throw new FoundryDBException(200, "Deserialization Error", "Response did not contain an adapter object.");
    }

    // ----- helpers -----

    private static T? Deserialize<T>(string json, string? rootProperty = null)
    {
        if (string.IsNullOrWhiteSpace(json)) return default;

        if (rootProperty is null)
            return JsonSerializer.Deserialize<T>(json, FoundryDBClient.JsonOptions);

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty(rootProperty, out var el))
            return JsonSerializer.Deserialize<T>(el.GetRawText(), FoundryDBClient.JsonOptions);

        // Fallback: attempt to deserialise the root element directly.
        return JsonSerializer.Deserialize<T>(json, FoundryDBClient.JsonOptions);
    }
}
