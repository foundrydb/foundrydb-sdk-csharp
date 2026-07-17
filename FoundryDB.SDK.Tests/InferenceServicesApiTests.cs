using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using FoundryDB.SDK;
using FoundryDB.SDK.Models;
using Xunit;

namespace FoundryDB.SDK.Tests;

/// <summary>
/// Tests for <see cref="FoundryDB.SDK.Inference.InferenceServicesApi"/>.
/// </summary>
public class InferenceServicesApiTests
{
    private static FoundryDBClient BuildClient(Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        var cfg = new FoundryDBConfig { ApiUrl = "https://api.foundrydb.com", Token = "tok" };
        var http = new HttpClient(new MockHttpHandler(handler)) { BaseAddress = new Uri(cfg.ApiUrl) };
        return new FoundryDBClient(cfg, http);
    }

    private static string AdapterJson(string status, string? serviceId, string? promotedAt)
    {
        return JsonSerializer.Serialize(new
        {
            id = "adp-1",
            organization_id = "org-1",
            inference_service_id = serviceId,
            base_model_id = "mistral-small",
            served_model_name = "support-bot",
            version = 3,
            files_bucket = "org-1-adapters",
            files_key_prefix = "support-bot/v3",
            adapter_sha256 = new string('a', 64),
            size_bytes = 104857600L,
            base_model_license = "apache-2.0",
            status,
            created_at = "2026-07-17T00:00:00Z",
            promoted_at = promotedAt
        });
    }

    private static RegisterInferenceAdapterRequest ValidRequest() => new()
    {
        BaseModelId = "mistral-small",
        ServedModelName = "support-bot",
        Version = 3,
        FilesBucket = "org-1-adapters",
        FilesKeyPrefix = "support-bot/v3",
        AdapterSha256 = new string('a', 64),
        SizeBytes = 104857600L,
        BaseModelLicense = "apache-2.0"
    };

    // ----- RegisterAdapterAsync -----

    [Fact]
    public async Task RegisterAdapterAsync_PostsToCorrectPathWithBody()
    {
        HttpMethod? method = null;
        string? path = null;
        string? body = null;
        using var client = BuildClient(req =>
        {
            method = req.Method;
            path = req.RequestUri?.PathAndQuery;
            body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return Responses.Status(HttpStatusCode.Created, "{\"adapter\":" + AdapterJson("uploaded", null, null) + "}");
        });

        var adapter = await client.InferenceServices.RegisterAdapterAsync(ValidRequest());

        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("/inference-services/adapters", path);
        Assert.NotNull(body);
        Assert.Contains("\"base_model_id\":\"mistral-small\"", body);
        Assert.Contains("\"served_model_name\":\"support-bot\"", body);
        Assert.Contains("\"adapter_sha256\"", body);
        Assert.Contains("\"size_bytes\":104857600", body);

        Assert.Equal("adp-1", adapter.Id);
        Assert.Equal("uploaded", adapter.Status);
        Assert.Null(adapter.InferenceServiceId);
        Assert.Equal(3, adapter.Version);
        Assert.Equal(104857600L, adapter.SizeBytes);
        Assert.Null(adapter.PromotedAt);
    }

    [Fact]
    public async Task RegisterAdapterAsync_NullRequest_ThrowsArgumentNullException()
    {
        using var client = BuildClient(_ => Responses.Ok("{}"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.InferenceServices.RegisterAdapterAsync(null!));
    }

    [Fact]
    public async Task RegisterAdapterAsync_MissingBaseModel_ThrowsArgumentException()
    {
        using var client = BuildClient(_ => Responses.Ok("{}"));
        var req = ValidRequest();
        req.BaseModelId = "";
        await Assert.ThrowsAsync<ArgumentException>(() => client.InferenceServices.RegisterAdapterAsync(req));
    }

    [Fact]
    public async Task RegisterAdapterAsync_ZeroVersion_ThrowsArgumentException()
    {
        using var client = BuildClient(_ => Responses.Ok("{}"));
        var req = ValidRequest();
        req.Version = 0;
        await Assert.ThrowsAsync<ArgumentException>(() => client.InferenceServices.RegisterAdapterAsync(req));
    }

    [Fact]
    public async Task RegisterAdapterAsync_Conflict_ThrowsFoundryDBException()
    {
        using var client = BuildClient(_ => Responses.Status(HttpStatusCode.Conflict, "{\"error\":\"already registered\"}"));
        var ex = await Assert.ThrowsAsync<FoundryDBException>(() => client.InferenceServices.RegisterAdapterAsync(ValidRequest()));
        Assert.Equal(409, ex.StatusCode);
    }

    // ----- ListAdaptersAsync -----

    [Fact]
    public async Task ListAdaptersAsync_SendsGetToCorrectPath()
    {
        HttpMethod? method = null;
        string? path = null;
        using var client = BuildClient(req =>
        {
            method = req.Method;
            path = req.RequestUri?.PathAndQuery;
            return Responses.Ok("{\"adapters\":[]}");
        });

        await client.InferenceServices.ListAdaptersAsync("svc-1");

        Assert.Equal(HttpMethod.Get, method);
        Assert.Equal("/inference-services/svc-1/adapters", path);
    }

    [Fact]
    public async Task ListAdaptersAsync_EmptyServiceId_ThrowsArgumentException()
    {
        using var client = BuildClient(_ => Responses.Ok("{\"adapters\":[]}"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.InferenceServices.ListAdaptersAsync(""));
    }

    [Fact]
    public async Task ListAdaptersAsync_ReturnsBoundAndUploadedVersions()
    {
        var uploaded = AdapterJson("uploaded", null, null);
        var active = AdapterJson("active", "svc-1", "2026-07-17T02:00:00Z");
        using var client = BuildClient(_ => Responses.Ok("{\"adapters\":[" + uploaded + "," + active + "]}"));

        var result = await client.InferenceServices.ListAdaptersAsync("svc-1");

        Assert.Equal(2, result.Count);
        Assert.Equal("uploaded", result[0].Status);
        Assert.Null(result[0].InferenceServiceId);
        Assert.Equal("active", result[1].Status);
        Assert.Equal("svc-1", result[1].InferenceServiceId);
        Assert.Equal("2026-07-17T02:00:00Z", result[1].PromotedAt);
    }

    [Fact]
    public async Task ListAdaptersAsync_EmptyArray_ReturnsEmptyList()
    {
        using var client = BuildClient(_ => Responses.Ok("{\"adapters\":[]}"));
        var result = await client.InferenceServices.ListAdaptersAsync("svc-1");
        Assert.Empty(result);
    }

    [Fact]
    public async Task ListAdaptersAsync_NotFound_ThrowsFoundryDBException()
    {
        using var client = BuildClient(_ => Responses.Status(HttpStatusCode.NotFound, "{\"error\":\"not found\"}"));
        var ex = await Assert.ThrowsAsync<FoundryDBException>(() => client.InferenceServices.ListAdaptersAsync("missing"));
        Assert.Equal(404, ex.StatusCode);
    }

    // ----- PromoteAdapterAsync -----

    [Fact]
    public async Task PromoteAdapterAsync_PostsToCorrectPath()
    {
        HttpMethod? method = null;
        string? path = null;
        using var client = BuildClient(req =>
        {
            method = req.Method;
            path = req.RequestUri?.PathAndQuery;
            return Responses.Ok("{\"adapter\":" + AdapterJson("active", "svc-1", "2026-07-17T02:00:00Z") + "}");
        });

        var adapter = await client.InferenceServices.PromoteAdapterAsync("svc-1", "adp-1");

        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("/inference-services/svc-1/adapters/adp-1/promote", path);
        Assert.Equal("active", adapter.Status);
        Assert.Equal("svc-1", adapter.InferenceServiceId);
        Assert.Equal("2026-07-17T02:00:00Z", adapter.PromotedAt);
    }

    [Fact]
    public async Task PromoteAdapterAsync_EmptyAdapterId_ThrowsArgumentException()
    {
        using var client = BuildClient(_ => Responses.Ok("{}"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.InferenceServices.PromoteAdapterAsync("svc-1", ""));
    }

    [Fact]
    public async Task PromoteAdapterAsync_BadRequest_ThrowsFoundryDBException()
    {
        using var client = BuildClient(_ => Responses.Status(HttpStatusCode.BadRequest, "{\"error\":\"base model mismatch\"}"));
        var ex = await Assert.ThrowsAsync<FoundryDBException>(() => client.InferenceServices.PromoteAdapterAsync("svc-1", "adp-1"));
        Assert.Equal(400, ex.StatusCode);
    }
}
