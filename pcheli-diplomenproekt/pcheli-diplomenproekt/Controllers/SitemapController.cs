using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using pcheli_diplomenproekt.Data;
using pcheli_diplomenproekt.Services;

namespace pcheli_diplomenproekt.Controllers;

/// <summary>sitemap.xml и robots.txt за търсачките.</summary>
[ApiExplorerSettings(IgnoreApi = true)]
public class SitemapController : Controller
{
    private readonly IConfiguration _config;
    public SitemapController(IConfiguration config) { _config = config; }

    private string BaseUrl => (_config["App:PublicUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');

    [HttpGet("/sitemap.xml")]
    public async Task<IActionResult> Sitemap([FromServices] ApplicationDbContext db)
    {
        var enc = System.Security.SecurityElement.Escape;
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
        void Add(string loc, DateTime? last = null) =>
            sb.Append($"<url><loc>{enc(loc)}</loc>{(last.HasValue ? $"<lastmod>{last:yyyy-MM-dd}</lastmod>" : "")}</url>\n");

        Add(BaseUrl + "/");
        foreach (var page in new[] { "contact", "delivery", "returns", "terms", "privacy", "cookies" })
            Add($"{BaseUrl}/{page}.html");
        foreach (var id in await db.Beekeepers.AsNoTracking().Where(b => b.IsActive).Select(b => b.Id).ToListAsync())
            Add($"{BaseUrl}/b/{id}");
        foreach (var id in await db.Products.AsNoTracking().Where(p => p.Beekeeper == null || p.Beekeeper.IsActive).Select(p => p.Id).ToListAsync())
            Add($"{BaseUrl}/p/{id}");
        sb.Append("</urlset>");
        return Content(sb.ToString(), "application/xml; charset=utf-8");
    }

    [HttpGet("/robots.txt")]
    public IActionResult Robots() => Content(
        $"User-agent: *\nAllow: /\nDisallow: /api/\nDisallow: /admin.html\nDisallow: /panel.html\nDisallow: /account.html\n\nSitemap: {BaseUrl}/sitemap.xml\n",
        "text/plain; charset=utf-8");

}

internal static class SeoPage
{
    public static string Layout(string title, string description, string body, string canonical, string? ogImage, string? jsonLd,
        string ogType = "article", string? extraScript = null)
    {
        var enc = HtmlText.Encoder;
        return $$"""
            <!doctype html>
            <html lang="bg">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{enc.Encode(title)}}</title>
              <meta name="description" content="{{enc.Encode(description)}}">
              <link rel="canonical" href="{{enc.Encode(canonical)}}">
              <meta property="og:type" content="{{enc.Encode(ogType)}}"><meta property="og:site_name" content="Пчелари България"><meta property="og:locale" content="bg_BG"><meta property="og:title" content="{{enc.Encode(title)}}">
              <meta property="og:description" content="{{enc.Encode(description)}}"><meta property="og:url" content="{{enc.Encode(canonical)}}">
              {{(ogImage is null ? "" : $"<meta property=\"og:image\" content=\"{enc.Encode(ogImage)}\">")}}
              <meta name="theme-color" content="#140a05">
              <link rel="manifest" href="/manifest.webmanifest">
              <link rel="icon" href="/favicon.ico">
              <link rel="stylesheet" href="/pages.css">
              {{(jsonLd is null ? "" : $"<script type=\"application/ld+json\">{jsonLd}</script>")}}
            </head>
            <body class="page">
              <header class="site-header"><div class="wrap">
                <a class="brand" href="/">🐝 Пчелари България</a>
                <nav><a href="/">Начало</a><a href="/#products">Каталог</a><a href="/#beekeepers">Пчелари</a><a href="/contact.html">Контакти</a><span id="site-tools"></span></nav>
              </div></header>
              <main class="wrap">{{body}}</main>
              <footer class="site-footer"><div class="wrap">© 2026 Пчелари България – национална платформа за чист мед и пчелен прашец.
                <div class="legal-links"><a href="/contact.html">Контакти</a> · <a href="/delivery.html">Доставка и плащане</a> · <a href="/returns.html">Връщане и рекламации</a> · <a href="/terms.html">Общи условия</a> · <a href="/privacy.html">Поверителност</a> · <a href="/cookies.html">Бисквитки</a></div></div></footer>
              <script src="/i18n.js"></script>
              <script src="/consent.js"></script>
              {{(extraScript is null ? "" : $"<script>{extraScript}</script>")}}
            </body>
            </html>
            """;
    }
}
