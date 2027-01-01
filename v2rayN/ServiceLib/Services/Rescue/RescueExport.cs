using System.Net;
using System.Text;

namespace ServiceLib.Services.Rescue;

/// <summary>
/// SaeidP Sp8: builds the one-file offline Rescue Tools page (<c>SaeidP-Rescue-Offline.html</c>) from a bundle's
/// rescue data — the Windows twin of SaeidPG Spg17 RescueExport. The file is self-contained (no font, script or
/// image from the network), works in any browser on a phone or a laptop, and carries NO passphrase, NO mirror
/// address and never the bundle's guide HTML. A guard drops to a clean template if a secret were ever found in it.
/// </summary>
public static class RescueExport
{
    public const string FileName = "SaeidP-Rescue-Offline.html";
    public const string ExportMarker = "SaeidP-Rescue-Offline";

    /// <summary>
    /// Private markers that must never appear in an exported page. The private domain is kept as character codes
    /// so it is not spelled out in the source or the built binary.
    /// </summary>
    private static readonly string[] Forbidden =
    [
        new string([(char)0x77, (char)0x73, (char)0x70, (char)0x6d, (char)0x6f]),
        new string([(char)0x73, (char)0x75, (char)0x72, (char)0x76, (char)0x69, (char)0x76, (char)0x61, (char)0x6c, (char)0x5f, (char)0x62, (char)0x75, (char)0x6e, (char)0x64, (char)0x6c, (char)0x65, (char)0x5f, (char)0x6b, (char)0x65, (char)0x79]),
    ];

    /// <summary>
    /// Builds the offline HTML for <paramref name="bundle" />. <paramref name="secretsToGuard" /> are the user's
    /// own secrets (passphrase, custom mirror): if any of them shows up in the rendered page, the clean template is
    /// returned instead so an export can never leak them.
    /// </summary>
    public static string BuildHtml(SurvivalBundle bundle, IEnumerable<string?>? secretsToGuard = null)
    {
        var html = Render(bundle);
        if (ContainsSecret(html, secretsToGuard))
        {
            return CleanTemplate(bundle);
        }
        return html;
    }

    /// <summary>Builds from the rescue JSON string the bundle produces (same rendering; used by tests).</summary>
    public static string BuildHtmlFromRescueJson(string rescueJson, IEnumerable<string?>? secretsToGuard = null)
    {
        var bundle = SurvivalBundleCodec.Parse(rescueJson);
        return bundle == null ? CleanTemplate(null) : BuildHtml(bundle, secretsToGuard);
    }

    private static bool ContainsSecret(string html, IEnumerable<string?>? secretsToGuard)
    {
        foreach (var bad in Forbidden)
        {
            if (html.Contains(bad, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        foreach (var secret in secretsToGuard ?? [])
        {
            if (!string.IsNullOrEmpty(secret) && html.Contains(secret, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Render(SurvivalBundle bundle)
    {
        var sb = new StringBuilder(64 * 1024);
        sb.Append("<!DOCTYPE html>\n<html lang=\"fa\" dir=\"rtl\">\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append($"<meta name=\"{ExportMarker}\" content=\"offline-rescue\">\n");
        sb.Append($"<meta name=\"robots\" content=\"noindex\">\n");
        sb.Append($"<title>{E(bundle.Title)} — خروجی آفلاین SaeidP</title>\n");
        sb.Append(Styles);
        sb.Append("</head>\n<body>\n<main class=\"page\">\n<header class=\"hero\">");
        sb.Append("<div class=\"kicker\">خروجی آفلاین SaeidP — ابزارهای نجات</div>");
        sb.Append($"<h1>{E(bundle.Title)}</h1>");
        sb.Append("<p class=\"sub\">این فایل کامل و مستقل است: بدون اینترنت باز می‌شود و هیچ رمز، آدرس آینه یا تنظیم شخصی داخل آن نیست.</p>");
        sb.Append("<div class=\"badges\">");
        sb.Append($"<span class=\"badge\">نسخهٔ بسته: {bundle.BundleVersion}</span>");
        sb.Append($"<span class=\"badge\">به‌روزرسانی: {E(bundle.UpdatedAt)}</span>");
        if (bundle.GuideVersion.Length > 0)
        {
            sb.Append($"<span class=\"badge\">راهنما: {E(bundle.GuideVersion)}</span>");
        }
        sb.Append("</div></header>\n");

        sb.Append("<div class=\"toc\">");
        foreach (var sec in bundle.RescueData.Sections)
        {
            sb.Append($"<a class=\"toc-row\" href=\"#s-{E(sec.Id)}\">{E(sec.Title)}<span class=\"toc-n\">{sec.Items.Count}</span></a>");
        }
        sb.Append("</div>\n");

        var id = 0;
        foreach (var sec in bundle.RescueData.Sections)
        {
            sb.Append($"<section class=\"card\" id=\"s-{E(sec.Id)}\">\n<h2>{E(sec.Title)}</h2>\n");
            if (sec.Note.Length > 0)
            {
                sb.Append($"<p class=\"note\">{E(sec.Note)}</p>\n");
            }
            if (sec.Warn.Length > 0)
            {
                sb.Append($"<p class=\"warn\">{E(sec.Warn)}</p>\n");
            }
            foreach (var item in sec.Items)
            {
                id++;
                sb.Append("<div class=\"item\">\n<div class=\"item-head\">");
                sb.Append($"<span class=\"label\">{E(item.Label.Length > 0 ? item.Label : "مقدار")}</span>");
                sb.Append($"<button type=\"button\" class=\"copy\" onclick=\"cp('v{id}', this)\">کپی</button>");
                sb.Append("</div>\n");
                sb.Append($"<pre class=\"v\" id=\"v{id}\">{E(item.Value)}</pre>\n");
                if (item.Note.Length > 0)
                {
                    sb.Append($"<div class=\"item-note\">{E(item.Note)}</div>\n");
                }
                sb.Append("</div>\n");
            }
            if (sec.History.Count > 0)
            {
                sb.Append($"<details class=\"hist\"><summary>تاریخچهٔ قبلی‌ها ({sec.History.Count})</summary>\n");
                foreach (var h in sec.History)
                {
                    id++;
                    sb.Append("<div class=\"item old\">\n<div class=\"item-head\">");
                    sb.Append($"<span class=\"label\">{E(h.Label.Length > 0 ? h.Label : "مقدار قبلی")}");
                    if (h.LastSeenAt.Length > 0)
                    {
                        sb.Append($" <span class=\"when\">· {E(h.LastSeenAt)}</span>");
                    }
                    sb.Append("</span>");
                    sb.Append($"<button type=\"button\" class=\"copy\" onclick=\"cp('v{id}', this)\">کپی</button>");
                    sb.Append("</div>\n");
                    sb.Append($"<pre class=\"v\" id=\"v{id}\">{E(h.Value)}</pre>\n");
                    if (h.Note.Length > 0)
                    {
                        sb.Append($"<div class=\"item-note\">{E(h.Note)}</div>\n");
                    }
                    sb.Append("</div>\n");
                }
                sb.Append("</details>\n");
            }
            sb.Append("</section>\n");
        }

        sb.Append("<footer><p>هر عدد را کپی کن و در برنامهٔ خودش وارد کن؛ این فایل هیچ چیزی را خودکار اعمال نمی‌کند. "
                  + "هیچ اتصال یا اسکن خودکاری انجام نمی‌شود.</p>");
        sb.Append($"<p class=\"stamp\">SaeidP — خروجی آفلاین ابزارهای نجات · نسخهٔ بسته {bundle.BundleVersion} · {E(bundle.UpdatedAt)}</p></footer>\n");
        sb.Append("</main>\n<script>\n");
        sb.Append(CopyScript);
        sb.Append("\n</script>\n</body>\n</html>\n");
        return sb.ToString();
    }

    /// <summary>The clean template used when the guard trips: no data at all, just a short honest note.</summary>
    public static string CleanTemplate(SurvivalBundle? bundle)
    {
        var version = bundle?.BundleVersion ?? 0;
        return "<!DOCTYPE html>\n<html lang=\"fa\" dir=\"rtl\">\n<head>\n<meta charset=\"utf-8\">\n"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            + $"<meta name=\"{ExportMarker}\" content=\"clean-template\">\n"
            + "<title>خروجی آفلاین SaeidP — فایل پاک</title>\n"
            + Styles
            + "</head>\n<body>\n<main class=\"page\">\n<header class=\"hero\"><div class=\"kicker\">خروجی آفلاین SaeidP</div>"
            + "<h1>ابزارهای نجات SaeidP</h1>"
            + "<p class=\"sub\">برای جلوگیری از لو رفتن یک مقدار شخصی، این فایل بدون داده ساخته شد. "
            + "از پنجرهٔ «ابزارهای نجات» دوباره خروجی بگیر.</p>"
            + (version > 0 ? $"<div class=\"badges\"><span class=\"badge\">نسخهٔ بسته: {version}</span></div>" : string.Empty)
            + "</header></main>\n</body>\n</html>\n";
    }

    private const string Styles =
        "<style>\n"
        + ":root{--bg:#0B0F14;--card:#111820;--line:#1E293B;--ink:#E2E8F0;--mut:#94A3B8;--em:#10B981;--em-l:#34D399;--warn:#FBBF24}\n"
        + "*{box-sizing:border-box}\n"
        + "html,body{margin:0;background:var(--bg);color:var(--ink)}\n"
        + "body{font-family:Vazirmatn,Tahoma,\"Segoe UI\",sans-serif;line-height:1.85;font-size:15.5px}\n"
        + ".page{max-width:900px;margin:0 auto;padding:18px 14px 48px}\n"
        + ".hero{background:linear-gradient(135deg,#0E2B29,#0B0F14);border:1px solid var(--line);border-right:5px solid var(--em);border-radius:18px;padding:20px 20px 16px;margin-bottom:14px}\n"
        + ".kicker{color:var(--em-l);font-weight:700;font-size:13.5px;margin-bottom:6px}\n"
        + "h1{margin:0 0 6px;font-size:23px;color:#F1F5F9}\n"
        + ".sub{margin:0 0 10px;color:var(--mut)}\n"
        + ".badges{display:flex;flex-wrap:wrap;gap:8px}\n"
        + ".badge{background:#0B0F14;border:1px solid #2A3A4E;color:var(--em-l);border-radius:999px;padding:2px 12px;font-size:13px}\n"
        + ".toc{display:flex;flex-direction:column;gap:6px;background:var(--card);border:1px solid var(--line);border-radius:16px;padding:12px 14px;margin-bottom:14px}\n"
        + ".toc-row{display:flex;justify-content:space-between;gap:10px;color:var(--ink);text-decoration:none;padding:5px 8px;border-radius:10px}\n"
        + ".toc-row:hover{background:#16202B}\n"
        + ".toc-n{color:var(--em-l);font-weight:700}\n"
        + ".card{background:var(--card);border:1px solid var(--line);border-radius:16px;padding:16px 16px 10px;margin:0 0 16px}\n"
        + ".card h2{margin:0 0 6px;font-size:18.5px;color:#F1F5F9;border-right:4px solid var(--em);padding-right:10px}\n"
        + ".note{color:var(--mut);margin:6px 0 10px;font-size:14.5px}\n"
        + ".warn{background:#3A2A12;border:1px solid #F59E0B;border-radius:12px;padding:9px 12px;color:#FDE68A;font-size:14px;margin:6px 0 12px}\n"
        + ".item{border:1px solid var(--line);border-radius:12px;padding:10px 12px;margin:0 0 10px;background:#0E141B}\n"
        + ".item.old{opacity:.86}\n"
        + ".item-head{display:flex;align-items:center;justify-content:space-between;gap:10px;margin-bottom:6px}\n"
        + ".label{font-weight:700;font-size:14px;color:#CBD5E1;overflow-wrap:anywhere}\n"
        + ".when{color:var(--mut);font-weight:400;font-size:12.5px}\n"
        + "pre.v{margin:0;white-space:pre-wrap;overflow-wrap:anywhere;word-break:break-word;direction:ltr;text-align:left;background:#0B0F14;border:1px solid #223042;border-radius:10px;padding:8px 10px;color:#A7F3D0;font-size:13px;max-height:190px;overflow:auto;font-family:Consolas,\"Courier New\",monospace}\n"
        + ".item-note{color:var(--mut);font-size:13.5px;margin-top:6px;overflow-wrap:anywhere}\n"
        + ".copy{flex:0 0 auto;background:var(--em);color:#04231A;border:0;border-radius:10px;padding:6px 14px;font:inherit;font-weight:700;font-size:13.5px;cursor:pointer}\n"
        + ".copy:active{transform:translateY(1px)}\n"
        + ".copy.ok{background:#0B0F14;color:var(--em-l);border:1px solid var(--em)}\n"
        + "details.hist{margin:4px 0 8px}\n"
        + "details.hist>summary{cursor:pointer;color:var(--em-l);font-size:14px;padding:6px 2px;list-style:none}\n"
        + "details.hist>summary::-webkit-details-marker{display:none}\n"
        + "details.hist>summary::before{content:\"▸ \";color:var(--em)}\n"
        + "details[open].hist>summary::before{content:\"▾ \"}\n"
        + "footer{color:var(--mut);font-size:13px;text-align:center;margin-top:18px}\n"
        + ".stamp{color:#64748B;font-size:12px}\n"
        + "@media (max-width:520px){.page{padding:12px 8px 40px}.hero{padding:16px 14px}.card{padding:12px 10px 8px}h1{font-size:20px}}\n"
        + "</style>\n";

    private const string CopyScript =
        "function cp(id, btn) {\n"
        + "  var el = document.getElementById(id);\n"
        + "  if (!el) { return; }\n"
        + "  var text = el.textContent || '';\n"
        + "  function done(ok) {\n"
        + "    var old = btn.getAttribute('data-old') || 'کپی';\n"
        + "    btn.setAttribute('data-old', old);\n"
        + "    btn.textContent = ok ? 'کپی شد ✓' : 'نشد';\n"
        + "    btn.classList.toggle('ok', ok);\n"
        + "    window.setTimeout(function () { btn.textContent = old; btn.classList.remove('ok'); }, 1400);\n"
        + "  }\n"
        + "  function fallback() {\n"
        + "    try {\n"
        + "      var ta = document.createElement('textarea');\n"
        + "      ta.value = text;\n"
        + "      ta.setAttribute('readonly', '');\n"
        + "      ta.style.position = 'fixed'; ta.style.top = '-1000px';\n"
        + "      document.body.appendChild(ta);\n"
        + "      ta.select();\n"
        + "      var ok = document.execCommand('copy');\n"
        + "      document.body.removeChild(ta);\n"
        + "      done(ok);\n"
        + "    } catch (e) { done(false); }\n"
        + "  }\n"
        + "  if (navigator.clipboard && navigator.clipboard.writeText) {\n"
        + "    navigator.clipboard.writeText(text).then(function () { done(true); }, fallback);\n"
        + "  } else { fallback(); }\n"
        + "}\n";
}
