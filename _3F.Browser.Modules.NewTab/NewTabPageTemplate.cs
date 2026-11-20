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
		string text = (ColorPattern.IsMatch(options.AccentHex ?? "") ? options.AccentHex : "#7950D9");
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
		return $"<!doctype html>\r\n<html lang=\"en\">\r\n<head>\r\n  <meta charset=\"utf-8\">\r\n  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\r\n  <meta name=\"color-scheme\" content=\"light\">\r\n  <title>New Tab — 3F</title>\r\n  <style>\r\n    :root {{\r\n      --accent: {text};\r\n      --accent-ink: {value2};\r\n      --accent-symbol: {value3};\r\n      --accent-edge: {value4};\r\n      --ink: #24183f;\r\n      --muted: #756c88;\r\n      --line: rgba(96, 76, 131, .25);\r\n      --glass: rgba(255, 255, 255, .72);\r\n      --font: \"{value5}\", \"Segoe UI\", sans-serif;\r\n      --wallpaper: {value6};\r\n    }}\r\n    * {{ box-sizing: border-box; }}\r\n    html, body {{ min-height: 100%; margin: 0; }}\r\n    body {{\r\n      color: var(--ink);\r\n      font-family: var(--font);\r\n      background-color: #ece5fa;\r\n      background-image:\r\n        linear-gradient(115deg, rgba(250,247,255,.58), rgba(238,229,255,.22) 48%, rgba(255,239,229,.33)),\r\n        var(--wallpaper),\r\n        radial-gradient(ellipse at 14% 12%, #fff9f3 0, #f1e8fc 46%, #e5dcf5 100%);\r\n      background-size: cover;\r\n      background-position: center;\r\n      background-attachment: fixed;\r\n    }}\r\n    .veil {{\r\n      min-height: 100vh;\r\n      padding: clamp(22px, 4vh, 42px) clamp(22px, 5vw, 76px) 78px;\r\n      background: linear-gradient(180deg, rgba(255,255,255,.08), rgba(255,255,255,.10));\r\n    }}\r\n    .page-head {{ display:flex; align-items:center; gap:15px; width:min(1080px,100%); margin:0 auto; }}\r\n    .brand-mark {{\r\n      display:grid; place-items:center; width:48px; height:48px; flex:none;\r\n      border-radius:16px; color:var(--accent-ink); background:var(--accent);\r\n      box-shadow:0 9px 24px rgba(72,46,120,.21); font-size:18px; font-weight:800; letter-spacing:-1px;\r\n    }}\r\n    .greeting {{ color:var(--muted); font-size:14px; letter-spacing:.02em; }}\r\n    .greeting strong {{ display:block; color:var(--ink); font-size:22px; font-weight:650; letter-spacing:-.04em; }}\r\n    .profile-dot {{\r\n      margin-left:auto; display:grid; place-items:center; width:38px; height:38px; border-radius:50%;\r\n      background:#fff; border:1px solid rgba(255,255,255,.82); color:var(--accent-symbol); font-weight:700;\r\n    }}\r\n    .search-wrap {{ width:min(650px,100%); margin:clamp(44px,8vh,82px) auto 0; }}\r\n    .search-label {{ margin:0 0 12px 19px; color:rgba(36,24,63,.74); font-size:13px; font-weight:600; }}\r\n    .search-box {{\r\n      display:flex; align-items:center; height:68px; padding:7px 9px 7px 22px; gap:13px;\r\n      border:2px solid var(--accent-edge); border-radius:24px; background:rgba(255,255,255,.88);\r\n      box-shadow:0 12px 34px rgba(54,39,81,.14), inset 0 0 0 1px rgba(255,255,255,.86);\r\n      transition:box-shadow .18s ease, transform .18s ease;\r\n    }}\r\n    .search-box:focus-within {{ box-shadow:0 0 0 4px color-mix(in srgb,var(--accent) 18%,transparent), 0 14px 36px rgba(54,39,81,.17); transform:translateY(-1px); }}\r\n    .google-g {{ display:grid; place-items:center; width:30px; height:30px; flex:none; border-radius:50%; background:#fff; color:#4285f4; font-size:22px; font-weight:700; }}\r\n    .search-box input {{ width:100%; min-width:0; border:0; outline:0; color:var(--ink); background:transparent; font:400 17px var(--font); }}\r\n    .search-box input::placeholder {{ color:#8d849d; opacity:1; }}\r\n    .search-submit {{ width:48px; height:48px; flex:none; border:0; border-radius:17px; color:var(--accent-ink); background:var(--accent); cursor:pointer; font-size:20px; }}\r\n    .search-submit:hover {{ filter:brightness(1.06); }}\r\n    .section {{ width:min(1080px,100%); margin:37px auto 0; }}\r\n    .section-head {{ display:flex; align-items:center; justify-content:space-between; margin:0 3px 14px; }}\r\n    .section-head h2 {{ margin:0; color:#39275c; font-size:16px; font-weight:650; letter-spacing:-.02em; }}\r\n    .section-head span {{ color:var(--muted); font-size:12px; }}\r\n    .shortcuts {{ display:grid; grid-template-columns:repeat(8,minmax(76px,1fr)); gap:11px; }}\r\n    .shortcut {{\r\n      min-width:0; min-height:110px; display:flex; flex-direction:column; align-items:center; justify-content:flex-start;\r\n      padding:11px 7px 9px; border:1px solid rgba(255,255,255,.60); border-radius:20px;\r\n      color:#35254f; text-decoration:none; background:rgba(255,255,255,.37); transition:transform .17s ease, background .17s ease, border-color .17s ease;\r\n    }}\r\n    .shortcut:hover {{ transform:translateY(-3px); border-color:rgba(121,80,217,.42); background:rgba(255,255,255,.78); }}\r\n    .shortcut-icon {{\r\n      display:grid; place-items:center; width:60px; height:60px; margin-bottom:8px; border-radius:18px;\r\n      border:1px solid rgba(255,255,255,.92); background:#fff; box-shadow:0 5px 16px rgba(49,36,75,.11);\r\n      color:var(--accent-symbol); font-size:24px; font-weight:750;\r\n    }}\r\n    .shortcut-icon.youtube {{ color:#fff; background:#ff0033; border:0; }}\r\n    .shortcut-icon.drive {{ color:#16794b; background:linear-gradient(145deg,#e7f7ed,#fff); }}\r\n    .shortcut-icon.docs {{ color:#4285f4; background:#fff; }}\r\n    .shortcut-icon.chat {{ color:#252432; }}\r\n    .shortcut-icon.store {{ color:#6c45c7; }}\r\n    .shortcut-name {{ width:100%; overflow:hidden; text-align:center; text-overflow:ellipsis; white-space:nowrap; font-size:12px; }}\r\n    .widgets-grid {{ display:grid; grid-template-columns:1fr 1.2fr 1fr; gap:14px; align-items:stretch; }}\r\n    .widget {{\r\n      min-height:220px; overflow:hidden; border:1px solid rgba(255,255,255,.76); border-radius:23px;\r\n      background:var(--glass); box-shadow:0 12px 30px rgba(48,34,73,.12); backdrop-filter:blur(18px); -webkit-backdrop-filter:blur(18px);\r\n    }}\r\n    .widget-head {{ display:flex; align-items:center; justify-content:space-between; padding:17px 19px 13px; border-bottom:1px solid var(--line); }}\r\n    .widget-head strong {{ font-size:14px; font-weight:650; }}\r\n    .widget-head small {{ color:var(--muted); font-size:11px; }}\r\n    .widget-content {{ padding:12px 18px 18px; }}\r\n    .weather-empty {{ display:flex; flex-direction:column; justify-content:center; align-items:flex-start; min-height:145px; gap:8px; }}\r\n    .weather-glyph {{ display:grid; place-items:center; width:42px; height:42px; border-radius:15px; color:var(--accent-symbol); background:#fff; font-size:22px; }}\r\n    .weather-empty p {{ margin:0; color:var(--muted); font-size:13px; }}\r\n    .weather-empty a, .wallpaper-content a {{ color:var(--ink); font-size:13px; font-weight:650; text-decoration:underline; text-underline-offset:3px; }}\r\n    .clocks {{ padding:0 17px; }}\r\n    .clock-row {{ display:flex; align-items:center; justify-content:space-between; min-height:43px; border-bottom:1px solid rgba(96,76,131,.17); }}\r\n    .clock-row:last-child {{ border-bottom:0; }}\r\n    .clock-city {{ color:#392c55; font-size:13px; }}\r\n    .clock-city small {{ display:block; margin-top:2px; color:var(--muted); font-size:10px; }}\r\n    .clock-time {{ color:#211537; font-size:17px; font-weight:650; font-variant-numeric:tabular-nums; }}\r\n    .wallpaper-content {{ display:flex; flex-direction:column; justify-content:space-between; min-height:155px; padding:18px; }}\r\n    .wallpaper-preview {{ height:87px; border:1px solid rgba(255,255,255,.85); border-radius:16px; background:linear-gradient(140deg,rgba(121,80,217,.22),rgba(250,216,200,.56)),var(--wallpaper),linear-gradient(145deg,#cdb9f3,#fff1e7); background-size:cover; background-position:center; }}\r\n    .wallpaper-content a {{ align-self:flex-start; display:inline-flex; gap:8px; align-items:center; padding:9px 13px; border-radius:13px; color:var(--accent-ink); background:var(--accent); }}\r\n    .customize {{\r\n      position:fixed; right:24px; bottom:22px; z-index:5; display:grid; place-items:center;\r\n      width:50px; height:50px; border:2px solid var(--accent-ink); border-radius:50%;\r\n      color:var(--accent-ink); background:var(--accent); box-shadow:0 8px 22px rgba(58,39,93,.28); text-decoration:none; font-size:21px;\r\n      transition:transform .17s ease, box-shadow .17s ease;\r\n    }}\r\n    .customize:hover {{ transform:translateY(-2px) rotate(-6deg); box-shadow:0 12px 25px rgba(58,39,93,.32); }}\r\n    [hidden] {{ display:none !important; }}\r\n    @media (max-width:950px) {{\r\n      .shortcuts {{ grid-template-columns:repeat(4,minmax(70px,1fr)); }}\r\n      .widgets-grid {{ grid-template-columns:1fr 1fr; }}\r\n      .widget.weather {{ grid-column:1 / -1; min-height:160px; }}\r\n    }}\r\n    @media (max-width:620px) {{\r\n      .veil {{ padding:20px 17px 82px; }}\r\n      .search-wrap {{ margin-top:45px; }}\r\n      .search-box {{ height:60px; border-radius:21px; }}\r\n      .search-box input {{ font-size:15px; }}\r\n      .shortcuts {{ grid-template-columns:repeat(4,minmax(60px,1fr)); gap:7px; }}\r\n      .shortcut {{ min-height:98px; padding:8px 3px; }}\r\n      .shortcut-icon {{ width:52px; height:52px; }}\r\n      .widgets-grid {{ grid-template-columns:1fr; }}\r\n      .widget.weather {{ grid-column:auto; }}\r\n      .widget {{ min-height:180px; }}\r\n      .page-head {{ gap:11px; }}\r\n      .greeting strong {{ font-size:19px; }}\r\n    }}\r\n  </style>\r\n</head>\r\n<body>\r\n  <main class=\"veil\">\r\n    <header class=\"page-head\">\r\n      <div class=\"brand-mark\" aria-label=\"3F\">3F</div>\r\n      <div class=\"greeting\">{value7}<strong>{value}</strong></div>\r\n      <div class=\"profile-dot\" aria-hidden=\"true\">3F</div>\r\n    </header>\r\n\r\n    <section class=\"search-wrap\" aria-label=\"Web search\">\r\n      <p class=\"search-label\">Search with Google or enter a question</p>\r\n      <form class=\"search-box\" action=\"{formAction}\" method=\"get\" data-3f-search>\r\n        <span class=\"google-g\" aria-hidden=\"true\">G</span>\r\n        <input name=\"q\" type=\"search\" autocomplete=\"off\" autofocus placeholder=\"Search with Google or enter address\" aria-label=\"Search the web with Google\">\r\n        <button class=\"search-submit\" type=\"submit\" aria-label=\"Search\">⌕</button>\r\n      </form>\r\n    </section>\r\n\r\n    <section class=\"section\" aria-label=\"Shortcuts\"{value8}>\r\n      <div class=\"section-head\"><h2>Shortcuts</h2><span>Your favorite places</span></div>\r\n      <nav class=\"shortcuts\">\r\n        <a class=\"shortcut\" href=\"https://www.youtube.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon youtube\">▶</span><span class=\"shortcut-name\">YouTube</span></a>\r\n        <a class=\"shortcut\" href=\"https://drive.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon drive\">◆</span><span class=\"shortcut-name\">Google Drive</span></a>\r\n        <a class=\"shortcut\" href=\"https://docs.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon docs\">▤</span><span class=\"shortcut-name\">Google Docs</span></a>\r\n        <a class=\"shortcut\" href=\"https://chatgpt.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon chat\">◎</span><span class=\"shortcut-name\">ChatGPT</span></a>\r\n        <a class=\"shortcut\" href=\"https://gemini.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon\">✦</span><span class=\"shortcut-name\">Gemini</span></a>\r\n        <a class=\"shortcut\" href=\"https://chromewebstore.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon store\">▧</span><span class=\"shortcut-name\">Web Store</span></a>\r\n        <a class=\"shortcut\" href=\"https://www.google.com/maps/\" rel=\"noreferrer\"><span class=\"shortcut-icon\">⌖</span><span class=\"shortcut-name\">Maps</span></a>\r\n        <a class=\"shortcut\" href=\"https://mail.google.com/\" rel=\"noreferrer\"><span class=\"shortcut-icon\">✉</span><span class=\"shortcut-name\">Gmail</span></a>\r\n      </nav>\r\n    </section>\r\n\r\n    <section class=\"section\" aria-label=\"Widgets\"{value9}>\r\n      <div class=\"section-head\"><h2>Widgets</h2><span>A little space for your day</span></div>\r\n      <div class=\"widgets-grid\">\r\n        <article class=\"widget weather\">\r\n          <div class=\"widget-head\"><strong>Weather</strong><small>Personalize</small></div>\r\n          <div class=\"widget-content weather-empty\">\r\n            <span class=\"weather-glyph\" aria-hidden=\"true\">☼</span>\r\n            <p>Add a city to personalize your start page.</p>\r\n            <a href=\"https://3f.local/appearance\">Choose a city&nbsp; ›</a>\r\n          </div>\r\n        </article>\r\n        <article class=\"widget\">\r\n          <div class=\"widget-head\"><strong>World clocks</strong><small>Local time</small></div>\r\n          <div class=\"clocks\">{RenderClocks()}</div>\r\n        </article>\r\n        <article class=\"widget\">\r\n          <div class=\"widget-head\"><strong>Your wallpaper</strong><small>Make it yours</small></div>\r\n          <div class=\"wallpaper-content\">\r\n            <div class=\"wallpaper-preview\" aria-hidden=\"true\"></div>\r\n            <a href=\"https://3f.local/appearance\"><span aria-hidden=\"true\">▣</span> Set wallpaper</a>\r\n          </div>\r\n        </article>\r\n      </div>\r\n    </section>\r\n  </main>\r\n  <a class=\"customize\" href=\"https://3f.local/appearance\" title=\"Customize this page\" aria-label=\"Customize this page\">✎</a>\r\n</body>\r\n</html>";
	}

	private static string SafeBackground(string? value)
	{
		if (string.IsNullOrEmpty(value) || value.Length > 7000000 || !ImagePattern.IsMatch(value))
		{
			return "radial-gradient(ellipse at 16% 9%, #fffaf5 0, #eee5fa 51%, #dfd5f1 100%)";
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
