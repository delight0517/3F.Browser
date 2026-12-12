using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using _3F.Browser.Modules.Appearance;
using _3F.Browser.Modules.Search;

namespace _3F.Browser.Modules.NewTab;

internal static class NewTabPageTemplate
{
	private static readonly Regex ColorPattern = new Regex("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant);

	private static readonly Regex FontPattern = new Regex("^[A-Za-z0-9][A-Za-z0-9 .,_-]{0,63}$", RegexOptions.CultureInvariant);

	private static readonly Regex ImagePattern = new Regex("^data:image/(?:png|jpeg|webp);base64,[A-Za-z0-9+/]*={0,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	private const int MaxBackgroundDataUriChars = 7000000;

	public static string Render(NewTabPageOptions options)
	{
		string value = WebUtility.HtmlEncode(Bound(options.DisplayName, 48, "there"));
		string text = (ColorPattern.IsMatch(options.AccentHex ?? "") ? options.AccentHex : "#4F8EF7");
		Color color = ColorTranslator.FromHtml(text);
		string value2 = ToHex(AccessibleColor.ForegroundFor(color));
		string value3 = ToHex(AccessibleColor.EnsureContrastOn(color, Color.White));
		string value4 = ToHex(AccessibleColor.EnsureContrastOn(color, Color.White, 3.0));
		string value5 = (FontPattern.IsMatch(options.FontFamily ?? "") ? options.FontFamily : "Segoe UI");
		string value6 = SafeBackground(options.BackgroundDataUri);
		int hour = DateTime.Now.Hour;
		string text2 = ((hour < 12) ? "Good morning" : ((hour >= 18) ? "Good evening" : "Good afternoon"));
		string value7 = text2;
		string value8 = (options.ShowShortcuts ? "" : " hidden");
		string value9 = (options.ShowWidgets ? "" : " hidden");
		string formAction = SearchProviderCatalog.Resolve(options.SearchProvider).FormAction;
		return $"<!doctype html>\r\n<html lang=\"en\">\r\n<head>\r\n  <meta charset=\"utf-8\">\r\n  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\r\n  <meta name=\"color-scheme\" content=\"dark\">\r\n  <title>New Tab — 3F</title>\r\n  <style>\r\n    :root {{       --accent: {text};       --accent-ink: #0F1115;       --accent-symbol: #4f8ef7;       --accent-edge: #4f8ef7;       --ink: #EDF0F5;       --muted: #8B929E;       --line: rgba(255, 255, 255, .09);       --glass: rgba(34, 34, 38, .92);       --font: \"{value5}\", \"Segoe UI Variable Text\", \"Pretendard\", \"Segoe UI\", sans-serif;       --mono: \"JetBrains Mono\", \"Cascadia Mono\", Consolas, monospace;       --wallpaper: {value6};     }}\r\n    * {{ box-sizing: border-box; }}\r\n    html, body {{ min-height: 100%; margin: 0; }}\r\n    body {{       color: var(--ink); font-family: var(--font); background-color: #111215;       background-image: linear-gradient(to right, rgba(255,255,255,.022) 1px, transparent 1px), linear-gradient(to bottom, rgba(255,255,255,.022) 1px, transparent 1px), var(--wallpaper);       background-size: 32px 32px, 32px 32px, cover; background-position: center; background-attachment: fixed;     }}\r\n    .veil {{ min-height: 100vh; padding: clamp(22px, 4vh, 42px) clamp(22px, 5vw, 76px) 78px; background: radial-gradient(ellipse at 50% 0%, rgba(79,142,247,.06), transparent 60%); }}\r\n    .page-head {{ display:flex; align-items:center; gap:14px; width:min(1080px,100%); margin:0 auto; padding-bottom:14px; border-bottom:1px solid var(--line); }}\r\n    .brand-mark {{ display:grid; place-items:center; width:38px; height:38px; flex:none; border-radius:4px; color:#0F1115; background:var(--accent); font-family:var(--mono); font-size:15px; font-weight:800; letter-spacing:-.5px; }}\r\n    .greeting {{ color:var(--muted); font-size:12px; letter-spacing:.03em; text-transform:uppercase; }}\r\n    .greeting strong {{ display:block; color:var(--ink); font-size:18px; font-weight:600; letter-spacing:-.02em; text-transform:none; }}\r\n    .profile-dot {{ margin-left:auto; display:grid; place-items:center; width:34px; height:34px; border-radius:4px; background:#181A1F; border:1px solid var(--line); color:var(--accent); font-family:var(--mono); font-size:12px; font-weight:700; }}\r\n    .search-wrap {{ width:min(680px,100%); margin:clamp(38px,7vh,68px) auto 0; }}\r\n    .search-label {{ margin:0 0 8px 2px; color:var(--muted); font-family:var(--mono); font-size:11px; font-weight:600; letter-spacing:.04em; text-transform:uppercase; }}\r\n    .search-box {{ display:flex; align-items:center; height:52px; padding:4px 6px 4px 14px; gap:10px; border:1px solid #2C303A; border-radius:6px; background:#181A1F; transition:border-color .15s ease, box-shadow .15s ease; }}\r\n    .search-box:focus-within {{ border-color:var(--accent); box-shadow:0 0 0 2px rgba(79,142,247,.22); }}\r\n    .google-g {{ display:grid; place-items:center; width:26px; height:26px; flex:none; border-radius:4px; background:#26262c; color:var(--accent); font-family:var(--mono); font-size:14px; font-weight:700; }}\r\n    .search-box input {{ width:100%; min-width:0; border:0; outline:0; color:var(--ink); background:transparent; font:400 15px var(--font); }}\r\n    .search-box input::placeholder {{ color:#6d6a65; opacity:1; }}\r\n    .search-submit {{ width:38px; height:38px; flex:none; border:0; border-radius:4px; color:#0F1115; background:var(--accent); cursor:pointer; font-size:17px; font-weight:700; }}\r\n    .search-submit:hover {{ filter:brightness(1.08); }}\r\n    .section {{ width:min(1080px,100%); margin:32px auto 0; }}\r\n    .section-head {{ display:flex; align-items:center; justify-content:space-between; margin:0 2px 12px; }}\r\n    .section-head h2 {{ margin:0; color:var(--ink); font-size:13px; font-weight:600; letter-spacing:.04em; text-transform:uppercase; }}\r\n    .section-head span {{ color:var(--muted); font-size:11px; font-family:var(--mono); }}\r\n    .shortcuts {{ display:grid; grid-template-columns:repeat(8,minmax(76px,1fr)); gap:8px; }}\r\n    .shortcut {{ min-width:0; min-height:92px; display:flex; flex-direction:column; align-items:center; justify-content:center; padding:10px 6px; border:1px solid var(--line); border-radius:6px; color:var(--ink); text-decoration:none; background:#181A1F; transition:border-color .15s ease, background .15s ease; }}\r\n    .shortcut:hover {{ border-color:var(--accent); background:#242429; }}\r\n    .shortcut-icon {{ display:grid; place-items:center; width:40px; height:40px; margin-bottom:8px; border-radius:4px; border:1px solid #323238; background:#26262c; color:var(--accent); font-size:18px; font-weight:700; }}\r\n    .shortcut-icon.youtube {{ color:#fff; background:#b91c1c; border-color:#b91c1c; }}\r\n    .shortcut-icon.drive {{ color:#34d399; background:#1d2b25; border-color:#264035; }}\r\n    .shortcut-icon.docs {{ color:#60a5fa; background:#1e2633; border-color:#2b3a4f; }}\r\n    .shortcut-icon.chat {{ color:#EDF0F5; background:#20232A; }}\r\n    .shortcut-icon.store {{ color:#4f8ef7; }}\r\n    .shortcut-name {{ width:100%; overflow:hidden; text-align:center; text-overflow:ellipsis; white-space:nowrap; font-size:11.5px; color:#d2cfc9; }}\r\n    .widgets-grid {{ display:grid; grid-template-columns:1fr 1.2fr 1fr; gap:10px; align-items:stretch; }}\r\n    .widget {{ min-height:196px; overflow:hidden; border:1px solid var(--line); border-radius:6px; background:var(--glass); }}\r\n    .widget-head {{ display:flex; align-items:center; justify-content:space-between; padding:12px 15px 10px; border-bottom:1px solid var(--line); background:#14161A; }}\r\n    .widget-head strong {{ font-size:12.5px; font-weight:600; letter-spacing:.02em; }}\r\n    .widget-head small {{ color:var(--muted); font-size:10.5px; font-family:var(--mono); }}\r\n    .widget-content {{ padding:12px 15px 15px; }}\r\n    .weather-empty {{ display:flex; flex-direction:column; justify-content:center; align-items:flex-start; min-height:130px; gap:8px; }}\r\n    .weather-glyph {{ display:grid; place-items:center; width:34px; height:34px; border-radius:4px; color:var(--accent); background:#2a2a30; border:1px solid #2C303A; font-size:17px; }}\r\n    .weather-empty p {{ margin:0; color:var(--muted); font-size:12px; }}\r\n    .weather-empty a, .wallpaper-content a {{ color:var(--accent); font-size:12px; font-weight:600; text-decoration:none; }}\r\n    .clocks {{ padding:0 15px; }}\r\n    .clock-row {{ display:flex; align-items:center; justify-content:space-between; min-height:38px; border-bottom:1px solid var(--line); }}\r\n    .clock-row:last-child {{ border-bottom:0; }}\r\n    .clock-city {{ color:var(--ink); font-size:12px; }}\r\n    .clock-city small {{ display:block; margin-top:1px; color:var(--muted); font-size:10px; font-family:var(--mono); }}\r\n    .clock-time {{ color:var(--accent); font-family:var(--mono); font-size:14px; font-weight:600; font-variant-numeric:tabular-nums; }}\r\n    .wallpaper-content {{ display:flex; flex-direction:column; justify-content:space-between; min-height:142px; padding:14px 15px; }}\r\n    .wallpaper-preview {{ height:78px; border:1px solid #2C303A; border-radius:4px; background:linear-gradient(135deg,#1f1f24,#2b2520),var(--wallpaper); background-size:cover; background-position:center; }}\r\n    .wallpaper-content a {{ align-self:flex-start; display:inline-flex; gap:6px; align-items:center; padding:7px 11px; border-radius:4px; color:#0F1115; background:var(--accent); font-weight:600; }}\r\n    .customize {{ position:fixed; right:20px; bottom:20px; z-index:5; display:grid; place-items:center; width:40px; height:40px; border:1px solid #2C303A; border-radius:6px; color:var(--accent); background:#181A1F; text-decoration:none; font-size:17px; transition:border-color .15s ease, background .15s ease; }}\r\n    .customize:hover {{ border-color:var(--accent); background:#20232A; }}\r\n    [hidden] {{ display:none !important; }}\r\n    @media (max-width:950px) {{ .shortcuts {{ grid-template-columns:repeat(4,minmax(70px,1fr)); }} .widgets-grid {{ grid-template-columns:1fr 1fr; }} .widget.weather {{ grid-column:1 / -1; min-height:150px; }} }}\r\n    @media (max-width:620px) {{ .veil {{ padding:18px 14px 72px; }} .search-wrap {{ margin-top:34px; }} .search-box {{ height:48px; }} .search-box input {{ font-size:14px; }} .shortcuts {{ grid-template-columns:repeat(4,minmax(60px,1fr)); gap:6px; }} .shortcut {{ min-height:84px; padding:8px 4px; }} .shortcut-icon {{ width:34px; height:34px; }} .widgets-grid {{ grid-template-columns:1fr; }} .widget.weather {{ grid-column:auto; }} .widget {{ min-height:160px; }} .page-head {{ gap:10px; }} .greeting strong {{ font-size:16px; }} }}\r\n  </style>\r\n</head>\r\n<body>\r\n  <main class=\"veil\">\r\n    <header class=\"page-head\">\r\n      <div class=\"brand-mark\" aria-label=\"3F\">3F</div>\r\n      <div class=\"greeting\">{value7}<strong>{value}</strong></div>\r\n      <div class=\"profile-dot\" aria-hidden=\"true\">3F</div>\r\n    </header>\r\n\r\n    <section class=\"search-wrap\" aria-label=\"Web search\">\r\n      <p class=\"search-label\">Search with Google or enter a question</p>\r\n      <form class=\"search-box\" action=\"{formAction}\" method=\"get\" data-3f-search>\r\n        <span class=\"google-g\" aria-hidden=\"true\">G</span>\r\n        <input name=\"q\" type=\"search\" autocomplete=\"off\" autofocus placeholder=\"Search with Google or enter address\" aria-label=\"Search the web with Google\">\r\n        <button class=\"search-submit\" type=\"submit\" aria-label=\"Search\">⌕</button>\r\n      </form>\r\n    </section>\r\n\r\n    <section class=\"section\" aria-label=\"Shortcuts\"{value8}>\r\n      <div class=\"section-head\"><h2>Shortcuts</h2><span>Your favorite places</span></div>\r\n      <nav class=\"shortcuts\">\r\n        <a class=\"shortcut\" href=\"https://www.youtube.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon youtube\">▶</span><span class=\"shortcut-name\">YouTube</span></a>\r\n        <a class=\"shortcut\" href=\"https://drive.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon drive\">◆</span><span class=\"shortcut-name\">Google Drive</span></a>\r\n        <a class=\"shortcut\" href=\"https://docs.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon docs\">▤</span><span class=\"shortcut-name\">Google Docs</span></a>\r\n        <a class=\"shortcut\" href=\"https://chatgpt.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon chat\">◎</span><span class=\"shortcut-name\">ChatGPT</span></a>\r\n        <a class=\"shortcut\" href=\"https://gemini.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon\">✦</span><span class=\"shortcut-name\">Gemini</span></a>\r\n        <a class=\"shortcut\" href=\"https://chromewebstore.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon store\">▧</span><span class=\"shortcut-name\">Web Store</span></a>\r\n        <a class=\"shortcut\" href=\"https://www.google.com/maps/\" rel=\"noreferrer\"><span class=\"shortcut-icon\">⌖</span><span class=\"shortcut-name\">Maps</span></a>\r\n        <a class=\"shortcut\" href=\"https://mail.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon\">✉</span><span class=\"shortcut-name\">Gmail</span></a>\r\n      </nav>\r\n    </section>\r\n\r\n    <section class=\"section\" aria-label=\"Widgets\"{value9}>\r\n      <div class=\"section-head\"><h2>Widgets</h2><span>A little space for your day</span></div>\r\n      <div class=\"widgets-grid\">\r\n        <article class=\"widget weather\">\r\n          <div class=\"widget-head\"><strong>Weather</strong><small>Personalize</small></div>\r\n          <div class=\"widget-content weather-empty\">\r\n            <span class=\"weather-glyph\" aria-hidden=\"true\">☼</span>\r\n            <p>Add a city to personalize your start page.</p>\r\n            <a href=\"https://3f.local/appearance\">Choose a city&nbsp; ›</a>\r\n          </div>\r\n        </article>\r\n        <article class=\"widget\">\r\n          <div class=\"widget-head\"><strong>World clocks</strong><small>Local time</small></div>\r\n          <div class=\"clocks\">{RenderClocks()}</div>\r\n        </article>\r\n        <article class=\"widget\">\r\n          <div class=\"widget-head\"><strong>Your wallpaper</strong><small>Make it yours</small></div>\r\n          <div class=\"wallpaper-content\">\r\n            <div class=\"wallpaper-preview\" aria-hidden=\"true\"></div>\r\n            <a href=\"https://3f.local/appearance\"><span aria-hidden=\"true\">▣</span> Set wallpaper</a>\r\n          </div>\r\n        </article>\r\n      </div>\r\n    </section>\r\n  </main>\r\n  <a class=\"customize\" href=\"https://3f.local/appearance\" title=\"Customize this page\" aria-label=\"Customize this page\">✎</a>\r\n</body>\r\n</html>";
	}

	private static string SafeBackground(string? value)
	{
		if (string.IsNullOrEmpty(value) || value.Length > 7000000 || !ImagePattern.IsMatch(value))
		{
			return "radial-gradient(ellipse at 18% 8%, rgba(79,142,247,.08) 0, rgba(20,20,23,0) 55%)";
		}
		return "url(\"" + value + "\")";
	}

	private static string RenderClocks()
	{
		DateTimeOffset now = DateTimeOffset.Now;
		(string, string, string)[] source = new(string, string, string)[4]
		{
			("Seoul", "KST · UTC+9", "Korea Standard Time"),
			("Berlin", "CET / CEST", "W. Europe Standard Time"),
			("Sydney", "AEST / AEDT", "AUS Eastern Standard Time"),
			("New York", "ET", "Eastern Standard Time")
		};
		return string.Join("", source.Select(delegate((string City, string Zone, string ZoneId) clock)
		{
			string value = "—";
			try
			{
				TimeZoneInfo destinationTimeZone = TimeZoneInfo.FindSystemTimeZoneById(clock.ZoneId);
				value = TimeZoneInfo.ConvertTime(now, destinationTimeZone).ToString("h:mm tt", CultureInfo.InvariantCulture);
			}
			catch (TimeZoneNotFoundException)
			{
			}
			catch (InvalidTimeZoneException)
			{
			}
			return $"<div class=\"clock-row\"><span class=\"clock-city\">{WebUtility.HtmlEncode(clock.City)}<small>{WebUtility.HtmlEncode(clock.Zone)}</small></span><time class=\"clock-time\">{value}</time></div>";
		}));
	}

	private static string Bound(string? value, int maxLength, string fallback)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return fallback;
		}
		string text = value.Trim();
		if (text.Length > maxLength)
		{
			return text.Substring(0, maxLength);
		}
		return text;
	}

	private static string ToHex(Color color)
	{
		return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
	}
}
