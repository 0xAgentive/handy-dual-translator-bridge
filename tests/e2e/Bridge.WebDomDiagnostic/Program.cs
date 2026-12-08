using System.Text.Json;
using Microsoft.Playwright;

var outputDirectory = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.GetFullPath(Path.Combine("evidence", "diagnostics", "google-web-dom"));
Directory.CreateDirectory(outputDirectory);
var syntheticSource = "Первая диагностическая строка HDTDIAG8041.\nВторая диагностическая строка остаётся отдельной.";

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
{
    Channel = "msedge",
    Headless = true,
    Timeout = 30000
});
await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
{
    ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
    Locale = "en-US"
});
var page = await context.NewPageAsync();
await page.GotoAsync("https://translate.google.com/?sl=ru&tl=en&hl=en&op=translate", new PageGotoOptions
{
    WaitUntil = WaitUntilState.DOMContentLoaded,
    Timeout = 30000
});

var source = page.Locator("textarea[aria-label='Source text']");
if (await source.CountAsync() != 1 || !await source.IsVisibleAsync())
{
    source = page.Locator("textarea[aria-label][autocomplete='off']");
}
await Task.Delay(1500);
await source.FillAsync("Разогрев страницы HDTWARM8041.");
await Task.Delay(4000);
await source.FillAsync(string.Empty);
await Task.Delay(1000);
await source.FillAsync(syntheticSource);
var screenshotPath = Path.Combine(outputDirectory, "page.synthetic.png");
await page.ScreenshotAsync(new PageScreenshotOptions { Path = screenshotPath, FullPage = true });
var profile = await page.EvaluateAsync<JsonElement>("""
() => {
  const visible = node => {
    if (!node || node.getAttribute('aria-hidden') === 'true') return false;
    const style = getComputedStyle(node);
    const rect = node.getBoundingClientRect();
    return style.display !== 'none' && style.visibility !== 'hidden' && rect.width > 0 && rect.height > 0;
  };
  const textMeta = node => {
    const value = String(('value' in node ? node.value : node.innerText || node.textContent) || '');
    return { length: value.length, marker_present: value.includes('HDTDIAG8041') };
  };
  const sample = (selector, limit = 12) => Array.from(document.querySelectorAll(selector)).slice(0, limit).map(node => ({
    tag: node.tagName,
    visible: visible(node),
    aria_label: node.getAttribute('aria-label'),
    role: node.getAttribute('role'),
    jsname: node.getAttribute('jsname'),
    class_names: String(node.className || '').split(/\s+/).filter(Boolean).slice(0, 6),
    data_language_for_alternatives: node.getAttribute('data-language-for-alternatives'),
    data_result_index: node.getAttribute('data-result-index'),
    data_language_code: node.getAttribute('data-language-code'),
    text: textMeta(node),
    ancestors: Array.from({ length: 5 }, (_, index) => index).reduce((items) => {
      const parent = items.length === 0 ? node.parentElement : items[items.length - 1].node?.parentElement;
      if (!parent) return items;
      items.push({
        node: parent,
        tag: parent.tagName,
        role: parent.getAttribute('role'),
        jsname: parent.getAttribute('jsname'),
        data_language_for_alternatives: parent.getAttribute('data-language-for-alternatives'),
        data_result_index: parent.getAttribute('data-result-index'),
        class_names: String(parent.className || '').split(/\s+/).filter(Boolean).slice(0, 6),
      });
      return items;
    }, []).map(({ node: _node, ...rest }) => rest),
  }));
  return {
    origin: location.origin,
    path: location.pathname,
    title: document.title,
    ready_state: document.readyState,
    html_language: document.documentElement.lang,
    source_editors: sample("textarea[aria-label], [contenteditable='true'][role='textbox']"),
    rendered_language_controls: sample("button[data-language-code], button[aria-label='Russian'], button[aria-label='English']", 30),
    target_panes: sample("[data-language-for-alternatives], [data-result-language]"),
    primary_markers: sample("[data-primary-translation]"),
    result_index_zero: sample("[data-result-index='0']"),
    jsname_results: sample("span[jsname='W297wb']"),
    class_results: sample("span.ryNqvb"),
    result_groups_kkblmb: sample("div.KkbLmb"),
    result_groups_lru31: sample("div.lRu31"),
    result_groups_hwtze: sample("span.HwtZe"),
    result_groups_jcahz: sample("span.jCAhz"),
    live_regions: sample("[aria-live='polite']"),
  };
}
""");

var profilePath = Path.Combine(outputDirectory, "dom-profile.synthetic.json");
await File.WriteAllTextAsync(profilePath, JsonSerializer.Serialize(profile, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"browser_version={browser.Version}");
Console.WriteLine($"screenshot={screenshotPath}");
Console.WriteLine($"dom_profile={profilePath}");

