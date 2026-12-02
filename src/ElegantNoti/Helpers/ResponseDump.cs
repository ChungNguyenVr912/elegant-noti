using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;

namespace ElegantNoti.Helpers;

/// <summary>
/// Writes the last raw response of a company API to responses\{name}.txt (overwritten each call)
/// so its exact format can be inspected. Cookie values are never written.
/// </summary>
public static class ResponseDump
{
    public static string Dir => Path.Combine(AppPaths.DataDir, "responses");

    public static void Write(string name, HttpResponseMessage response, string body)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var req = response.RequestMessage;
            var sb = new StringBuilder();
            sb.AppendLine($"Time:   {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Request: {req?.Method} {req?.RequestUri}");
            if (req != null)
            {
                foreach (var h in req.Headers)
                    sb.AppendLine($"  > {h.Key}: {(IsCookie(h.Key) ? CookieNames(h.Value) : string.Join(", ", h.Value))}");
            }
            sb.AppendLine($"Status: {(int)response.StatusCode} {response.ReasonPhrase}");
            foreach (var h in response.Headers.Concat(response.Content.Headers))
                sb.AppendLine($"  < {h.Key}: {(IsCookie(h.Key) ? CookieNames(h.Value) : string.Join(", ", h.Value))}");
            sb.AppendLine($"Body ({body.Length} chars):");
            sb.AppendLine(body.Length == 0 ? "<empty>" : body);
            File.WriteAllText(Path.Combine(Dir, name + ".txt"), sb.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Log.Write(ex, "ResponseDump");
        }
    }

    private static bool IsCookie(string header) =>
        header.Equals("Cookie", StringComparison.OrdinalIgnoreCase)
        || header.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase);

    /// <summary>"A=1; B=2" → "A=***; B=***" (Set-Cookie attributes after the first ';' are kept).</summary>
    private static string CookieNames(System.Collections.Generic.IEnumerable<string> values) =>
        string.Join(" | ", values.Select(v =>
        {
            var parts = v.Split(';');
            bool isSetCookieAttrs = parts.Skip(1).Any(p => p.Contains("Path", StringComparison.OrdinalIgnoreCase)
                || p.Contains("Expires", StringComparison.OrdinalIgnoreCase) || p.Contains("HttpOnly", StringComparison.OrdinalIgnoreCase));
            var masked = parts.Select((p, i) =>
            {
                if (isSetCookieAttrs && i > 0) return p;
                int eq = p.IndexOf('=');
                return eq > 0 ? p[..(eq + 1)] + "***" : p;
            });
            return string.Join(";", masked);
        }));
}
