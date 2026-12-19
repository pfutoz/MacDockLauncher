using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacDockLauncher.Services;

/// <summary>
/// URLアイテム用にWebサイトのファビコンを裏でこっそり取得してローカルにキャッシュしとく係やで。
/// 社内LANのサイト（localhost / プライベートIP）も外部サイトもバッチリ対応してんねん。
/// </summary>
public static partial class FaviconService
{
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    static FaviconService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) MacDockLauncher/1.0");
    }

    public static string GetCacheDirectory()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MacDockLauncher",
            "favicons");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetCacheFilePath(string url)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim().ToLowerInvariant()));
        string name = Convert.ToHexString(hash)[..16].ToLowerInvariant();
        return Path.Combine(GetCacheDirectory(), name + ".ico");
    }

    public static ImageSource? TryLoadCachedFavicon(string url, int minPreferredPixelSize = 0)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        string path = GetCacheFilePath(url);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            return DecodeImageBytes(bytes, minPreferredPixelSize);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<ImageSource?> FetchAndCacheAsync(string url, int minPreferredPixelSize = 0)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        byte[]? bytes = null;
        bool isLocal = IsLocalOrPrivateHost(uri.Host);

        if (!isLocal)
        {
            // 1. 外部サイトはまず高解像度 (128px) の Google Favicon サービスを優先取得（高速＆くっきり）
            var googleFavicon = new Uri($"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(uri.Host)}&sz=128");
            bytes = await TryDownloadImageBytesAsync(googleFavicon, minPreferredPixelSize).ConfigureAwait(false);

            // 2. HTML内の apple-touch-icon (180x180) や高解像度 <link rel="icon"> を探索
            if (bytes is null)
            {
                Uri? htmlIconUri = await TryDiscoverIconFromHtmlAsync(uri).ConfigureAwait(false);
                if (htmlIconUri is not null)
                {
                    bytes = await TryDownloadImageBytesAsync(htmlIconUri, minPreferredPixelSize).ConfigureAwait(false);
                }
            }

            // 3. 最後に /favicon.ico へフォールバック
            if (bytes is null)
            {
                var rootFavicon = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/favicon.ico");
                bytes = await TryDownloadImageBytesAsync(rootFavicon, minPreferredPixelSize).ConfigureAwait(false);
            }
        }
        else
        {
            // 社内LAN / ローカルサイトは外部通信せず /favicon.ico → HTML <link> の順で取得
            var rootFavicon = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/favicon.ico");
            bytes = await TryDownloadImageBytesAsync(rootFavicon, minPreferredPixelSize).ConfigureAwait(false);

            if (bytes is null)
            {
                Uri? htmlIconUri = await TryDiscoverIconFromHtmlAsync(uri).ConfigureAwait(false);
                if (htmlIconUri is not null)
                {
                    bytes = await TryDownloadImageBytesAsync(htmlIconUri, minPreferredPixelSize).ConfigureAwait(false);
                }
            }
        }

        if (bytes is null)
        {
            return null;
        }

        ImageSource? image = DecodeImageBytes(bytes, minPreferredPixelSize);
        if (image is null)
        {
            return null;
        }

        try
        {
            File.WriteAllBytes(GetCacheFilePath(url), bytes);
        }
        catch
        {
            // キャッシュ保存失敗は無視してメモリ上の画像を返す
        }

        return image;
    }

    public static bool IsLocalOrPrivateHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            !host.Contains('.'))
        {
            return true;
        }

        if (IPAddress.TryParse(host, out IPAddress? ip))
        {
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
            {
                return b[0] == 10 ||
                       b[0] == 127 ||
                       (b[0] == 192 && b[1] == 168) ||
                       (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
            }
            return IPAddress.IsLoopback(ip);
        }

        return false;
    }

    public static async Task<string?> FetchPageTitleAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(uri).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (html.Length > 100_000)
            {
                html = html[..100_000];
            }

            return ExtractTitleFromHtml(html);
        }
        catch
        {
            return null;
        }
    }

    public static string? ExtractTitleFromHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        string? raw = null;
        Match titleMatch = TitleTagRegex().Match(html);
        if (titleMatch.Success)
        {
            raw = titleMatch.Groups[1].Value;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            Match ogMatch = OgTitleRegex().Match(html);
            if (ogMatch.Success)
            {
                raw = ogMatch.Groups[1].Success ? ogMatch.Groups[1].Value : ogMatch.Groups[2].Value;
            }
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string decoded = WebUtility.HtmlDecode(raw);
        string normalized = WhitespaceRegex().Replace(decoded, " ").Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return normalized.Length > 80 ? normalized[..80].TrimEnd() + "…" : normalized;
    }

    public static Uri? ExtractIconHrefFromHtml(string html, Uri baseUri)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        Uri? bestUri = null;
        int bestScore = -1;

        foreach (Match match in LinkTagRegex().Matches(html))
        {
            string tag = match.Value;
            if (!RelIconRegex().IsMatch(tag))
            {
                continue;
            }

            Match hrefMatch = HrefRegex().Match(tag);
            if (!hrefMatch.Success)
            {
                continue;
            }

            string href = hrefMatch.Groups[1].Value.Trim();
            if (string.IsNullOrEmpty(href) || href.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!Uri.TryCreate(baseUri, href, out Uri? resolved))
            {
                continue;
            }

            int score = 10;
            if (tag.Contains("apple-touch-icon", StringComparison.OrdinalIgnoreCase))
            {
                score += 200;
            }

            Match sizeMatch = SizesRegex().Match(tag);
            if (sizeMatch.Success && int.TryParse(sizeMatch.Groups[1].Value, out int px))
            {
                score += Math.Min(px, 256);
            }

            if (href.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                score += 20;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestUri = resolved;
            }
        }

        return bestUri;
    }

    private static async Task<Uri?> TryDiscoverIconFromHtmlAsync(Uri pageUri)
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(pageUri).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (html.Length > 100_000)
            {
                html = html[..100_000];
            }

            return ExtractIconHrefFromHtml(html, pageUri);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> TryDownloadImageBytesAsync(Uri iconUri, int minPreferredPixelSize)
    {
        try
        {
            using HttpResponseMessage resp = await Http.GetAsync(iconUri).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            byte[] data = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (data.Length < 32 || data.Length > 2 * 1024 * 1024)
            {
                return null;
            }

            // HTMLエラーページ等や低解像度アイコンを誤って採用しないようデコード＆解像度検証
            return DecodeImageBytes(data, minPreferredPixelSize) is not null ? data : null;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? DecodeImageBytes(byte[] bytes, int minPreferredPixelSize = 0)
    {
        try
        {
            // まず原寸解像度を軽く確認し、低解像度（例: 16x16）ならスキップできるようにする
            if (minPreferredPixelSize > 0)
            {
                using var probeMs = new MemoryStream(bytes);
                BitmapDecoder decoder = BitmapDecoder.Create(probeMs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if (decoder.Frames.Count == 0)
                {
                    return null;
                }
                int maxNative = decoder.Frames.Max(f => Math.Min(f.PixelWidth, f.PixelHeight));
                if (maxNative < minPreferredPixelSize)
                {
                    return null;
                }
            }

            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.DecodePixelWidth = 128;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTagRegex();

    [GeneratedRegex(@"rel\s*=\s*[""'][^""']*(?:icon|apple-touch-icon)[^""']*[""']", RegexOptions.IgnoreCase)]
    private static partial Regex RelIconRegex();

    [GeneratedRegex(@"href\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex HrefRegex();

    [GeneratedRegex(@"sizes\s*=\s*[""'](\d+)x\d+", RegexOptions.IgnoreCase)]
    private static partial Regex SizesRegex();

    [GeneratedRegex(@"<title\b[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTagRegex();

    [GeneratedRegex(@"<meta\b[^>]*(?:property\s*=\s*[""']og:title[""'][^>]*content\s*=\s*[""']([^""']+)[""']|content\s*=\s*[""']([^""']+)[""'][^>]*property\s*=\s*[""']og:title[""'])", RegexOptions.IgnoreCase)]
    private static partial Regex OgTitleRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}

