using System.Net.Http.Json;
using System.Text.Json;
using PDF2MD.Core.Models;

namespace PDF2MD.Core.Integrations;

public static class CrossRefService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    static CrossRefService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("PDF2MD/2.0 (mailto:academic-tool@localhost)");
    }

    public static async Task EnrichMetadataByDoiAsync(DocumentMetadata meta, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(meta.Doi)) return;

        try
        {
            var url = $"https://api.crossref.org/works/{Uri.EscapeDataString(meta.Doi.Trim())}";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return;

            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("message", out var msg)) return;

            if (msg.TryGetProperty("title", out var titles) && titles.ValueKind == JsonValueKind.Array && titles.GetArrayLength() > 0)
            {
                var t = titles[0].GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(t)) meta.Title = t;
            }

            if (msg.TryGetProperty("author", out var authors) && authors.ValueKind == JsonValueKind.Array && authors.GetArrayLength() > 0)
            {
                var list = new List<string>();
                foreach (var a in authors.EnumerateArray())
                {
                    var given = a.TryGetProperty("given", out var g) ? g.GetString()?.Trim() : "";
                    var family = a.TryGetProperty("family", out var f) ? f.GetString()?.Trim() : "";
                    var full = $"{given} {family}".Trim();
                    if (!string.IsNullOrWhiteSpace(full)) list.Add(full);
                }
                if (list.Count > 0) meta.Authors = list;
            }

            if (msg.TryGetProperty("container-title", out var container) && container.ValueKind == JsonValueKind.Array && container.GetArrayLength() > 0)
            {
                var j = container[0].GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(j)) meta.Journal = j;
            }

            if (msg.TryGetProperty("volume", out var vol))
                meta.Volume = vol.GetString()?.Trim();

            if (msg.TryGetProperty("issue", out var iss))
                meta.Issue = iss.GetString()?.Trim();

            if (msg.TryGetProperty("page", out var pg))
                meta.PageRange = pg.GetString()?.Trim();

            if (!meta.Year.HasValue && msg.TryGetProperty("issued", out var issued) &&
                issued.TryGetProperty("date-parts", out var dp) &&
                dp.ValueKind == JsonValueKind.Array && dp.GetArrayLength() > 0 &&
                dp[0].ValueKind == JsonValueKind.Array && dp[0].GetArrayLength() > 0)
            {
                if (dp[0][0].TryGetInt32(out var yr))
                    meta.Year = yr;
            }
        }
        catch
        {
            // Offline or timeout — silently keep local metadata
        }
    }
}
