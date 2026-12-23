using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PDF2MD.Core.Models;

namespace PDF2MD.Core.Integrations;

/// <summary>
/// Optional OpenAI-compatible Vision API (works with local Ollama, OpenAI, OpenRouter, etc.)
/// to transcribe difficult cropped formulas, borderless tables, or scanned pages.
/// </summary>
public static partial class VisionAiService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(120)
    };

    private static readonly HttpClient QuickHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    [GeneratedRegex(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ThinkBlockRegex();

    [GeneratedRegex(@"^```[a-zA-Z0-9_-]*\s*\r?\n([\s\S]*?)\r?\n```\s*$", RegexOptions.Compiled)]
    private static partial Regex CodeFenceRegex();

    public static bool IsLocalOllamaEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return false;
        return endpoint.Contains("localhost:11434", StringComparison.OrdinalIgnoreCase) ||
               endpoint.Contains("127.0.0.1:11434", StringComparison.OrdinalIgnoreCase);
    }

    public static string GetOllamaBaseUrl(string? endpoint)
    {
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            return $"{uri.Scheme}://{uri.Authority}";
        return "http://localhost:11434";
    }

    /// <summary>
    /// Checks if Ollama is already listening; if not, starts 'ollama serve' silently in the background.
    /// </summary>
    public static async Task<(bool Running, string Message)> EnsureOllamaRunningAsync(string? endpoint = null, CancellationToken ct = default)
    {
        var baseUrl = GetOllamaBaseUrl(endpoint);
        if (await IsOllamaReachableAsync(baseUrl, ct))
            return (true, "Ollama já está em execução.");

        var ollamaExe = FindOllamaExecutable();
        if (ollamaExe == null)
            return (false, "Executável do Ollama não encontrado no computador.");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ollamaExe,
                Arguments = "serve",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            return (false, $"Não foi possível iniciar o Ollama: {ex.Message}");
        }

        // Wait up to 8 seconds for Ollama HTTP server to come up
        for (int i = 0; i < 16; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(500, ct);
            if (await IsOllamaReachableAsync(baseUrl, ct))
                return (true, "Ollama iniciado automaticamente.");
        }

        return (false, "Ollama foi iniciado, mas ainda não respondeu na porta 11434.");
    }

    private static async Task<bool> IsOllamaReachableAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            using var resp = await QuickHttp.GetAsync($"{baseUrl}/api/tags", ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindOllamaExecutable()
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidate = Path.Combine(localApp, "Programs", "Ollama", "ollama.exe");
        if (File.Exists(candidate)) return candidate;

        // Check PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(dir.Trim(), "ollama.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static async Task<List<string>> ListOllamaModelsAsync(string? endpoint = null, CancellationToken ct = default)
    {
        var baseUrl = GetOllamaBaseUrl(endpoint);
        var models = new List<string>();
        try
        {
            using var resp = await QuickHttp.GetAsync($"{baseUrl}/api/tags", ct);
            if (!resp.IsSuccessStatusCode) return models;

            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out var nameEl))
                    {
                        var name = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(name))
                            models.Add(name);
                    }
                }
            }
        }
        catch { }

        // Put vision-capable models first
        return models
            .OrderByDescending(m =>
                m.Contains("vl", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("vision", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("llava", StringComparison.OrdinalIgnoreCase) ||
                m.Contains("minicpm-v", StringComparison.OrdinalIgnoreCase))
            .ThenBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<(bool Success, string Message)> TestConnectionAsync(ConversionOptions options, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(options.VisionAiEndpoint))
            return (false, "Informe o endpoint da API.");

        var model = string.IsNullOrWhiteSpace(options.VisionAiModel) ? "qwen3-vl:8b" : options.VisionAiModel.Trim();

        if (IsLocalOllamaEndpoint(options.VisionAiEndpoint))
        {
            var (running, msg) = await EnsureOllamaRunningAsync(options.VisionAiEndpoint, ct);
            if (!running)
                return (false, msg);

            var installed = await ListOllamaModelsAsync(options.VisionAiEndpoint, ct);
            if (installed.Count == 0)
                return (false, "Ollama está rodando, mas nenhum modelo foi encontrado.");

            bool found = installed.Any(m => m.Equals(model, StringComparison.OrdinalIgnoreCase) ||
                                            m.Equals($"{model}:latest", StringComparison.OrdinalIgnoreCase));
            if (!found)
                return (false, $"Ollama conectado, mas o modelo '{model}' não está instalado. Disponíveis: {string.Join(", ", installed.Take(5))}");
        }

        // Send a lightweight test completion
        try
        {
            var payload = new
            {
                model,
                max_tokens = 16,
                temperature = 0.0,
                messages = new object[]
                {
                    new { role = "user", content = "Responda apenas: OK" }
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, options.VisionAiEndpoint);
            if (!string.IsNullOrWhiteSpace(options.VisionAiApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.VisionAiApiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            var sw = Stopwatch.StartNew();
            using var resp = await Http.SendAsync(req, ct);
            sw.Stop();

            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(ct);
                var snippet = errBody.Length > 140 ? errBody[..140] + "..." : errBody;
                return (false, $"Erro HTTP {(int)resp.StatusCode}: {snippet}");
            }

            return (true, $"Conectado ao modelo '{model}' com sucesso ({sw.Elapsed.TotalSeconds:0.0} s).");
        }
        catch (TaskCanceledException)
        {
            return (false, "Tempo esgotado aguardando resposta do modelo (timeout de 120 s).");
        }
        catch (Exception ex)
        {
            return (false, $"Falha na conexão: {ex.Message}");
        }
    }

    public static async Task<string?> TranscribeImageAsync(
        string pngPath,
        string prompt,
        ConversionOptions options,
        CancellationToken ct)
    {
        if (!options.EnableVisionAi || string.IsNullOrWhiteSpace(options.VisionAiEndpoint) || !File.Exists(pngPath))
            return null;

        try
        {
            if (IsLocalOllamaEndpoint(options.VisionAiEndpoint))
            {
                var (running, _) = await EnsureOllamaRunningAsync(options.VisionAiEndpoint, ct);
                if (!running) return null;
            }

            var bytes = await File.ReadAllBytesAsync(pngPath, ct);
            var b64 = Convert.ToBase64String(bytes);

            var payload = new
            {
                model = string.IsNullOrWhiteSpace(options.VisionAiModel) ? "qwen3-vl:8b" : options.VisionAiModel.Trim(),
                temperature = 0.0,
                messages = new object[]
                {
                    new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new { type = "text", text = prompt },
                            new { type = "image_url", image_url = new { url = $"data:image/png;base64,{b64}" } }
                        }
                    }
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, options.VisionAiEndpoint);
            if (!string.IsNullOrWhiteSpace(options.VisionAiApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.VisionAiApiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                var raw = choices[0].GetProperty("message").GetProperty("content").GetString();
                return CleanModelResponse(raw);
            }
        }
        catch
        {
            // Non-fatal fallback to rule-based extraction
        }
        return null;
    }

    /// <summary>
    /// Strips reasoning blocks (&lt;think&gt;...&lt;/think&gt;) and Markdown/LaTeX code fences from vision model responses.
    /// </summary>
    public static string? CleanModelResponse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var cleaned = ThinkBlockRegex().Replace(raw, string.Empty).Trim();

        // Handle unclosed <think> if model hit token limit mid-thought
        var openThink = cleaned.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (openThink >= 0)
            cleaned = cleaned[..openThink].Trim();

        var fence = CodeFenceRegex().Match(cleaned);
        if (fence.Success)
            cleaned = fence.Groups[1].Value.Trim();

        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }
}
