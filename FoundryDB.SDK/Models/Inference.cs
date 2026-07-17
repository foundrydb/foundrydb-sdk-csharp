using System.Text.Json.Serialization;

namespace FoundryDB.SDK.Models;

/// <summary>
/// One version of a customer LoRA fine-tuned adapter in the serving registry of
/// a managed inference service (an open-weight LLM served by vLLM on a dedicated
/// GPU). The adapter is trained on the organisation's data and its weights stored
/// in Files (object storage); promoting it downloads the weights onto the
/// base-model GPU, verifies their hash, and hot-loads them into vLLM. Once
/// active, the service answers to the adapter as
/// <c>foundrydb_managed/&lt;served_model_name&gt;</c> on the OpenAI-compatible
/// endpoint. An adapter never leaves its owning organisation's boundary.
/// </summary>
public class InferenceModelAdapter
{
    /// <summary>Unique adapter identifier (UUID).</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Owning organisation. An adapter is only servable on that organisation's GPU.</summary>
    [JsonPropertyName("organization_id")]
    public string OrganizationId { get; set; } = string.Empty;

    /// <summary>
    /// The service currently serving this adapter. Null while the row is only
    /// uploaded and not yet promoted.
    /// </summary>
    [JsonPropertyName("inference_service_id")]
    public string? InferenceServiceId { get; set; }

    /// <summary>The base model the adapter was trained against; promote rejects a mismatch with the service's model.</summary>
    [JsonPropertyName("base_model_id")]
    public string BaseModelId { get; set; } = string.Empty;

    /// <summary>Customer-facing name the adapter answers to in the OpenAI-wire model field (<c>foundrydb_managed/&lt;served_model_name&gt;</c>).</summary>
    [JsonPropertyName("served_model_name")]
    public string ServedModelName { get; set; } = string.Empty;

    /// <summary>Monotonic version per (organisation, served model name). Rollback re-promotes a prior version.</summary>
    [JsonPropertyName("version")]
    public int Version { get; set; }

    /// <summary>Files (object storage) bucket holding the adapter artifact.</summary>
    [JsonPropertyName("files_bucket")]
    public string FilesBucket { get; set; } = string.Empty;

    /// <summary>Files key prefix locating the adapter artifact within the bucket.</summary>
    [JsonPropertyName("files_key_prefix")]
    public string FilesKeyPrefix { get; set; } = string.Empty;

    /// <summary>Hash of the adapter weights, verified after download before loading so a tampered or partial artifact never serves.</summary>
    [JsonPropertyName("adapter_sha256")]
    public string AdapterSha256 { get; set; } = string.Empty;

    /// <summary>Artifact size in bytes, used for the vLLM adapter slot and VRAM headroom budget.</summary>
    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    /// <summary>The base-model license that travels with the weights; promote enforces its commercial-use terms.</summary>
    [JsonPropertyName("base_model_license")]
    public string? BaseModelLicense { get; set; }

    /// <summary>
    /// Lifecycle state: "uploaded" (weights in Files, not yet on a GPU), "active"
    /// (loaded and serving), "superseded" (replaced by a newer promoted version,
    /// re-promotable for rollback), or "archived" (retired, no longer promotable).
    /// </summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    /// <summary>Creation timestamp (RFC 3339).</summary>
    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    /// <summary>When the adapter last became active. Null until its first promote.</summary>
    [JsonPropertyName("promoted_at")]
    public string? PromotedAt { get; set; }

    /// <summary>Soft-deletion timestamp, when set.</summary>
    [JsonPropertyName("deleted_at")]
    public string? DeletedAt { get; set; }
}

/// <summary>
/// Request body for registering an uploaded LoRA fine-tuned adapter version in
/// the serving registry. Sent by the producer (the fine-tuning workflow) after
/// uploading the adapter artifact (<c>adapter_model.safetensors</c> and
/// <c>adapter_config.json</c>) to the organisation's Files bucket. The owning
/// organisation is resolved from the caller's auth, or from
/// <see cref="OrganizationId"/> when set and the caller is a member of it; it is
/// never trusted from the artifact.
/// </summary>
public class RegisterInferenceAdapterRequest
{
    /// <summary>
    /// Register the adapter under a specific organisation the caller belongs to
    /// (a platform admin may target any). Omit to use the caller's active
    /// organisation.
    /// </summary>
    [JsonPropertyName("organization_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OrganizationId { get; set; }

    /// <summary>The base model the adapter was trained against; it must later match the serving service's model id or Hugging Face repo. Required.</summary>
    [JsonPropertyName("base_model_id")]
    public string BaseModelId { get; set; } = string.Empty;

    /// <summary>
    /// Customer-facing name the adapter answers to, becoming
    /// <c>foundrydb_managed/&lt;served_model_name&gt;</c>. Letters, digits, '.',
    /// '_' and '-' only, at most 128 characters. Required.
    /// </summary>
    [JsonPropertyName("served_model_name")]
    public string ServedModelName { get; set; } = string.Empty;

    /// <summary>Monotonic version per (organisation, served model name); must be at least 1. Required.</summary>
    [JsonPropertyName("version")]
    public int Version { get; set; }

    /// <summary>The organisation's Files bucket holding the adapter artifact. Required.</summary>
    [JsonPropertyName("files_bucket")]
    public string FilesBucket { get; set; } = string.Empty;

    /// <summary>Files key prefix holding <c>adapter_model.safetensors</c> and <c>adapter_config.json</c>. Required.</summary>
    [JsonPropertyName("files_key_prefix")]
    public string FilesKeyPrefix { get; set; } = string.Empty;

    /// <summary>The 64-character lowercase hex sha256 of <c>adapter_model.safetensors</c>, re-verified after download before loading. Required.</summary>
    [JsonPropertyName("adapter_sha256")]
    public string AdapterSha256 { get; set; } = string.Empty;

    /// <summary>Size of the adapter artifact in bytes; must not be negative. Required.</summary>
    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    /// <summary>The base-model license that travels with the weights. Optional.</summary>
    [JsonPropertyName("base_model_license")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BaseModelLicense { get; set; }
}
