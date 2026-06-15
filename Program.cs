using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;

string[] COUNTRY_KEYWORDS = { "il", "israel", "🇮🇱", "israeli", "hebrew" };

const string SPACEHEY_BASE_URL = "https://spacehey.com";
const string SPACEHEY_PROFILE_URL = "/profile?id=";

using var httpClient = CreateConfiguredHttpClient();
var context = BrowsingContext.New(Configuration.Default);

int page = 1;

while (true)
{
    string? browseHtml = await FetchDirectoryPageAsync(httpClient, page);
    if (string.IsNullOrEmpty(browseHtml)) break;

    var browseDocument = await context.OpenAsync(req => req.Content(browseHtml));
    var userUrls = ExtractProfileUrls(browseDocument);

    Console.WriteLine($"Found {userUrls.Count} URLs to search through on page {page}..\n");

    if (userUrls.Count == 0)
    {
        HandleEmptyResults(browseHtml);
        break;
    }

    await ProcessProfileBatchAsync(userUrls, httpClient, context);

    page++;
    await Task.Delay(3000);
}

#region Setup & Network Helpers

HttpClient CreateConfiguredHttpClient()
{
    var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
    client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
    return client;
}

async Task<string?> FetchDirectoryPageAsync(HttpClient client, int pageNumber)
{
    string url = SPACEHEY_BASE_URL + $"/browse?page={pageNumber}&view=online";
    Console.WriteLine($"\n[Page {pageNumber}] Fetching feed directory...");

    try
    {
        return await client.GetStringAsync(url);
    }
    catch (TaskCanceledException)
    {
        Console.WriteLine($"[TIMEOUT] Directory page {pageNumber} timed out.");
        return null;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[ERROR] Failed to fetch directory page {pageNumber}: {ex.Message}");
        return null;
    }
}

#endregion

#region Parsing & Scanning Tasks

List<IElement> ExtractProfileUrls(IDocument document)
{
    return document.QuerySelectorAll("a")
        .Where(link => link.GetAttribute("href")?.Contains(SPACEHEY_PROFILE_URL) ?? false)
        .DistinctBy(link => link.GetAttribute("href"))
        .ToList();
}

async Task ProcessProfileBatchAsync(List<IElement> urls, HttpClient client, IBrowsingContext ctx)
{
    foreach (var url in urls)
    {
        string? href = url.GetAttribute("href");
        if (string.IsNullOrEmpty(href)) continue;

        await IntoduceRandomDelayAsync();
        Console.WriteLine($"Reading {href}...");

        await TryScanProfileAsync(SPACEHEY_BASE_URL + href, client, ctx);
    }
}

async Task TryScanProfileAsync(string profileUrl, HttpClient client, IBrowsingContext ctx)
{
    try
    {
        string profileHtml = await client.GetStringAsync(profileUrl);
        var profileDocument = await ctx.OpenAsync(req => req.Content(profileHtml));

        string pageText = profileDocument.Body?.TextContent ?? string.Empty;
        string? matchedKeyword = FindMatchingKeyword(pageText);

        if (matchedKeyword == null) return;

        Console.WriteLine($"[MATCH] Profile found: {profileUrl} [{matchedKeyword}]");
    }
    catch (TaskCanceledException)
    {
        Console.WriteLine($"[TIMEOUT] Request to {profileUrl} hung and was dropped.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error scanning {profileUrl}: {ex.Message}");
    }
}

string? FindMatchingKeyword(string text)
{
    return COUNTRY_KEYWORDS.FirstOrDefault(keyword =>
        Regex.IsMatch(text, $@"\b{Regex.Escape(keyword)}\b", RegexOptions.IgnoreCase));
}

#endregion

#region Utility Methods

async Task IntoduceRandomDelayAsync()
{
    int delayMs = Random.Shared.Next(2500, 5500);
    await Task.Delay(delayMs);
}

void HandleEmptyResults(string rawHtml)
{
    if (rawHtml.Contains("Cloudflare") || rawHtml.Contains("Just a moment"))
    {
        Console.WriteLine("[BLOCKED] Cloudflare security wall detected. Halting task engine.");
        return;
    }

    Console.WriteLine("Finished search. No more profiles found.");
}

#endregion
