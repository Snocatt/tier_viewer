using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TierViewer;

/// <summary>An AI service the user can pick. Ids are stored in settings.json.</summary>
public sealed record AiProviderInfo(string Id, string Name, string Badge, bool NeedsKey, string DefaultUrl, string DefaultModel);

/// <summary>One answer: the text, or Blocked when the service refused, or Error.</summary>
public sealed record AiReply(string? Text, bool Blocked = false, string? Error = null)
{
    public bool Ok => Text != null && !Blocked && Error == null;
}

/// <summary>
/// AI providers (local Ollama, Gemini, Grok, any OpenAI-compatible server), API keys in the
/// Windows Credential Manager, and the per-feature provider choice.
/// </summary>
public static class Ai
{
    public const string None = "none";
    public static readonly AiProviderInfo[] Providers =
    {
        new(None, L.T("ai.None (AI off)", "None (AI off)"), "", false, "", ""),
        new("ollama", L.T("ai.Ollama (this PC)", "Ollama (this PC)"), L.T("ai.No content limits · runs on this PC · free", "No content limits · runs on this PC · free"), false, "http://localhost:11434", "gemma4:12b"),
        new("gemini", L.T("ai.Google Gemini", "Google Gemini"), L.T("ai.Some adult lines or tags may be blocked", "Some adult lines or tags may be blocked"), true, "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-2.5-flash"),
        new("grok", L.T("ai.xAI Grok", "xAI Grok"), L.T("ai.Adult content mostly allowed", "Adult content mostly allowed"), true, "https://api.x.ai/v1", "grok-4-fast-non-reasoning"),
        new("openai", L.T("ai.OpenAI-compatible", "OpenAI-compatible"), L.T("ai.OpenAI and Claude often refuse adult content; lo", "OpenAI and Claude often refuse adult content; local servers (LM Studio, llama.cpp) have no limits"), true, "https://api.openai.com/v1", "gpt-4.1-mini"),
    };

    /// <summary>Features that can use their own provider. Key → label.</summary>
    public static readonly (string Key, string Label)[] Features =
    {
        ("tags", L.T("ai.Tag categories", "Tag categories")),
        ("subtitles", L.T("ai.Subtitle translation", "Subtitle translation")),
    };

    public static AiProviderInfo Info(string? id) => Providers.FirstOrDefault(p => p.Id == id) ?? Providers[0];

    /// <summary>The provider a feature uses: its own choice, else the default one.</summary>
    public static string ProviderFor(string feature)
    {
        var s = Settings.Current;
        return s.AiFeatures.TryGetValue(feature, out var p) && !string.IsNullOrEmpty(p) ? p : s.AiProvider;
    }

    public static string Url(string provider)
    {
        var s = Settings.Current;
        return (s.AiUrls.TryGetValue(provider, out var u) && !string.IsNullOrWhiteSpace(u) ? u : Info(provider).DefaultUrl).TrimEnd('/');
    }

    public static string Model(string provider)
    {
        var s = Settings.Current;
        return s.AiModels.TryGetValue(provider, out var m) && !string.IsNullOrWhiteSpace(m) ? m : Info(provider).DefaultModel;
    }

    /// <summary>The client for a feature, or null when AI is off for it.</summary>
    public static AiClient? For(string feature) =>
        Client(ProviderFor(feature), null, Settings.Current.AiFeatureModels.GetValueOrDefault(feature));

    public static AiClient? Client(string provider, string? url, string? model)
    {
        if (provider == None || Info(provider).Id == None) return null;
        url = string.IsNullOrWhiteSpace(url) ? Url(provider) : url.Trim().TrimEnd('/');
        model = string.IsNullOrWhiteSpace(model) ? Model(provider) : model.Trim();
        return provider == "ollama" ? new OllamaClient(url, model) : new OpenAiClient(provider, url, model, Secrets.Get(provider));
    }

    internal static readonly HttpClient Http = MakeHttp();

    static HttpClient MakeHttp()
    {
        // Local models can take a minute to load before the first answer.
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Id, "1.0"));
        return c;
    }

    /// <summary>The first JSON object in a reply (models sometimes wrap it in text or ``` fences).</summary>
    public static JsonNode? ParseJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        int start = text.IndexOf('{'), end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try { return JsonNode.Parse(text[start..(end + 1)]); }
        catch (JsonException) { return null; }
    }

    static readonly string[] RefusalWords = { "content_filter", "safety", "prohibited", "blocked", "policy", "refus" };

    internal static bool LooksBlocked(string? text) =>
        text != null && RefusalWords.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
}

public abstract class AiClient
{
    public string Url { get; }
    public string Model { get; }
    protected AiClient(string url, string model) { Url = url; Model = model; }

    /// <summary>Ask once. A JSON schema makes the answer a JSON object of that shape where the service supports it.</summary>
    public abstract Task<AiReply> ChatAsync(string system, string user, JsonObject? schema, CancellationToken ct);

    /// <summary>Free the graphics memory a local model holds, where the server can (others do nothing).</summary>
    public virtual Task UnloadAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>The models the server offers.</summary>
    public abstract Task<List<string>> ModelsAsync(CancellationToken ct);

    protected static async Task<(bool Ok, string Body, int Code)> Send(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await Ai.Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        return (res.IsSuccessStatusCode, body, (int)res.StatusCode);
    }

    protected static StringContent Json(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    protected static string Short(string body)
    {
        try
        {
            var n = JsonNode.Parse(body);
            var msg = n?["error"] is JsonObject o ? o["message"]?.GetValue<string>() : n?["error"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(msg)) return msg;
        }
        catch (Exception) { }
        return body.Length > 200 ? body[..200] : body;
    }
}

/// <summary>Ollama's own API (/api/chat): JSON schema output and thinking turned off.</summary>
public sealed class OllamaClient : AiClient
{
    public OllamaClient(string url, string model) : base(url, model) { }

    public override async Task<AiReply> ChatAsync(string system, string user, JsonObject? schema, CancellationToken ct)
    {
        bool think = true;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var body = new JsonObject
            {
                ["model"] = Model,
                ["stream"] = false,
                ["keep_alive"] = "5m",
                ["options"] = new JsonObject { ["temperature"] = 0, ["num_ctx"] = 8192 },
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = system },
                    new JsonObject { ["role"] = "user", ["content"] = user }),
            };
            // Thinking only slows simple jobs down. gpt-oss can't turn it off, only down.
            if (think) body["think"] = Model.StartsWith("gpt-oss", StringComparison.OrdinalIgnoreCase) ? "low" : false;
            if (schema != null) body["format"] = schema.DeepClone();
            var (ok, text, _) = await Send(new HttpRequestMessage(HttpMethod.Post, Url + "/api/chat") { Content = Json(body) }, ct);
            if (!ok)
            {
                var msg = Short(text);
                if (think && msg.Contains("think", StringComparison.OrdinalIgnoreCase)) { think = false; continue; }
                return new AiReply(null, Error: msg);
            }
            var content = JsonNode.Parse(text)?["message"]?["content"]?.GetValue<string>()?.Trim();
            return string.IsNullOrEmpty(content) ? new AiReply(null, Blocked: true) : new AiReply(content);
        }
        return new AiReply(null, Error: L.T("ai.No answer", "No answer"));
    }

    /// <summary>Ollama keeps a model in graphics memory for minutes after its last answer; this lets go of them now
    /// (they load again by themselves on the next question).</summary>
    public override async Task UnloadAsync(CancellationToken ct)
    {
        try
        {
            var (ok, text, _) = await Send(new HttpRequestMessage(HttpMethod.Get, Url + "/api/ps"), ct);
            if (!ok || JsonNode.Parse(text)?["models"] is not JsonArray models) return;
            foreach (var m in models)
                if (m?["name"]?.GetValue<string>() is { } name)
                    await Send(new HttpRequestMessage(HttpMethod.Post, Url + "/api/generate")
                    { Content = Json(new JsonObject { ["model"] = name, ["keep_alive"] = 0 }) }, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { }
    }

    public override async Task<List<string>> ModelsAsync(CancellationToken ct)
    {
        var (ok, text, _) = await Send(new HttpRequestMessage(HttpMethod.Get, Url + "/api/tags"), ct);
        if (!ok) throw new InvalidOperationException(Short(text));
        return (JsonNode.Parse(text)?["models"] as JsonArray ?? new JsonArray())
            .Select(m => m?["name"]?.GetValue<string>()).OfType<string>()
            .Where(n => !n.Contains("embed", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>Any server with the OpenAI chat API: OpenAI, Gemini, Grok, LM Studio, OpenRouter, …</summary>
public sealed class OpenAiClient : AiClient
{
    readonly string _provider;
    readonly string? _key;
    public OpenAiClient(string provider, string url, string model, string? key) : base(url, model) { _provider = provider; _key = key; }

    HttpRequestMessage Request(HttpMethod method, string path, JsonNode? body)
    {
        var req = new HttpRequestMessage(method, Url + path);
        if (!string.IsNullOrEmpty(_key)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        if (body != null) req.Content = Json(body);
        return req;
    }

    public override async Task<AiReply> ChatAsync(string system, string user, JsonObject? schema, CancellationToken ct)
    {
        bool useSchema = schema != null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var body = new JsonObject
            {
                ["model"] = Model,
                ["temperature"] = 0,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = system },
                    new JsonObject { ["role"] = "user", ["content"] = user }),
            };
            if (useSchema)
                body["response_format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject { ["name"] = "answer", ["schema"] = schema!.DeepClone() },
                };
            var (ok, text, code) = await Send(Request(HttpMethod.Post, "/chat/completions", body), ct);
            if (!ok)
            {
                var msg = Short(text);
                // Some servers don't take JSON schemas: ask again without one (the prompt still asks for JSON).
                if (useSchema && code == 400 && !Ai.LooksBlocked(msg)) { useSchema = false; continue; }
                return Ai.LooksBlocked(msg) ? new AiReply(null, Blocked: true, Error: msg) : new AiReply(null, Error: $"{code}: {msg}");
            }
            var choice = JsonNode.Parse(text)?["choices"]?[0];
            var finish = choice?["finish_reason"]?.GetValue<string>();
            var content = choice?["message"]?["content"]?.GetValue<string>()?.Trim();
            var refusal = choice?["message"]?["refusal"]?.GetValue<string>();
            if (finish == "content_filter" || !string.IsNullOrEmpty(refusal) || string.IsNullOrEmpty(content))
                return new AiReply(null, Blocked: true, Error: refusal);
            return new AiReply(content);
        }
        return new AiReply(null, Error: "No answer");
    }

    public override async Task<List<string>> ModelsAsync(CancellationToken ct)
    {
        var (ok, text, code) = await Send(Request(HttpMethod.Get, "/models", null), ct);
        if (!ok) throw new InvalidOperationException($"{code}: {Short(text)}");
        return (JsonNode.Parse(text)?["data"] as JsonArray ?? new JsonArray())
            .Select(m => m?["id"]?.GetValue<string>()).OfType<string>()
            .Select(n => n.StartsWith("models/") ? n[7..] : n)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>API keys in the Windows Credential Manager, which encrypts them for this Windows user, never in settings.json:
/// generic credentials "TierPlayer:ai:&lt;provider&gt;", and "TierPlayer:tags:&lt;site&gt;" for tag search (<see cref="SiteKeys"/>).</summary>
public static class Secrets
{
    static string Target(string name) => $"{AppInfo.SecretsId}:{(name.Contains(':') ? name : "ai:" + name)}";

    public static string? Get(string provider)
    {
        if (!CredRead(Target(provider), 1, 0, out var ptr)) return null;
        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            if (cred.CredentialBlobSize == 0 || cred.CredentialBlob == IntPtr.Zero) return null;
            return Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2);
        }
        finally { CredFree(ptr); }
    }

    /// <summary>Store a key; empty removes it.</summary>
    public static void Set(string provider, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) { CredDelete(Target(provider), 1, 0); return; }
        var bytes = Encoding.Unicode.GetBytes(key.Trim());
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var cred = new CREDENTIAL
            {
                Type = 1, // generic
                TargetName = Target(provider),
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = 2, // local machine
                UserName = AppInfo.Id,
            };
            if (!CredWrite(ref cred, 0)) throw new InvalidOperationException("Windows refused to save the key (error " + Marshal.GetLastWin32Error() + ").");
        }
        finally { Marshal.FreeHGlobal(blob); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredWrite(ref CREDENTIAL credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")]
    static extern void CredFree(IntPtr buffer);
}
