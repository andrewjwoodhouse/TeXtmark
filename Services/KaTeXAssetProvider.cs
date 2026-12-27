using System.Reflection;

namespace ModE.Services;

/// <summary>
/// Serves bundled offline KaTeX JavaScript, CSS, and WOFF2 math fonts directly from
/// embedded assembly resources so LaTeX rendering works 100% offline in single-file builds.
/// </summary>
public static class KaTeXAssetProvider
{
    public const string VirtualHost = "textmark-katex.assets";
    public const string BaseUrl = $"https://{VirtualHost}/";

    private static readonly Assembly ResourceAssembly = typeof(KaTeXAssetProvider).Assembly;

    public static (Stream? Content, string ContentType) TryOpenAsset(string requestUri)
    {
        if (!requestUri.StartsWith(BaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            return (null, string.Empty);
        }

        string relative = requestUri[BaseUrl.Length..];
        int queryIdx = relative.IndexOf('?', StringComparison.Ordinal);
        if (queryIdx >= 0)
        {
            relative = relative[..queryIdx];
        }

        string trimmed = relative.TrimStart('/');
        string resourceName = trimmed.StartsWith("mermaid/", StringComparison.OrdinalIgnoreCase)
            ? "Mermaid/" + trimmed["mermaid/".Length..]
            : trimmed.StartsWith("graphviz/", StringComparison.OrdinalIgnoreCase)
                ? "Graphviz/" + trimmed["graphviz/".Length..]
                : "KaTeX/" + trimmed;
        Stream? stream = ResourceAssembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return (null, string.Empty);
        }

        string contentType = Path.GetExtension(relative).ToLowerInvariant() switch
        {
            ".js" => "application/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".woff2" => "font/woff2",
            _ => "application/octet-stream"
        };

        return (stream, contentType);
    }
}

