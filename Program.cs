using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;

string[] COUNTRY_KEYWORDS = { "il", "israel", "🇮🇱", "israeli", "hebrew" };

const int RETRY_TIMEOUT_ATTEMPTS = 3;

const string SPACEHEY_BASE_URL = "https://spacehey.com";
const string SPACEHEY_PROFILE_URL = "/profile?id=";
char[] loadDecor = { '|', '/', '—', '\\' };

using var httpClient = CreateConfiguredHttpClient();
var context = BrowsingContext.New(Configuration.Default);

await Run();

async Task Run()
{
    List<IElement> userUrls = new();
    int page = 1;
    int loadDecorCount = 0;

    string asciiArt = """
             __                 ____              
            / /___  _________ _/ / /_  ___  __  __
           / / __ \/ ___/ __ `/ / __ \/ _ \/ / / /
          / / /_/ / /__/ /_/ / / / / /  __/ /_/ / 
         /_/\____/\___/\__,_/_/_/ /_/\___/\__, /  
                                         /____/   
        """;

    Console.WriteLine(asciiArt);
    Console.WriteLine("\n\nBeware that this tool takes a while to run to avoid getting flagged as spam :(\n");
    Console.WriteLine($"Your current selected keywords: {string.Join(", ", COUNTRY_KEYWORDS)}");
    Console.WriteLine("Scraping online users...");

    while (true)
    {
        //Console.Write($"\r{loadDecor[loadDecorCount]} Loading profiles from page {page}...");
        Console.Write($"\r{loadDecor[loadDecorCount]} Loaded {userUrls.Count} profiles from {page - 1} {(page - 1 == 1 ? "page" : "pages")}...");

        string? browseHtml = await FetchDirectoryPageAsync(httpClient, page);

        for (int i = 0; i < RETRY_TIMEOUT_ATTEMPTS; i++)
        {
            browseHtml = await FetchDirectoryPageAsync(httpClient, page);
            if (!string.IsNullOrEmpty(browseHtml)) break;
        }

        if (string.IsNullOrEmpty(browseHtml)) break;

        var browseDocument = await context.OpenAsync(req => req.Content(browseHtml));

        List<IElement> fetchedUrls = ExtractProfileUrls(browseDocument);
        if (fetchedUrls.Count == 0) break;

        userUrls.AddRange(fetchedUrls);

        await IntoduceRandomDelayAsync();
        loadDecorCount = (loadDecorCount + 1) % loadDecor.Length;
        page++;
    }

    userUrls = userUrls.DistinctBy(u => u.GetAttribute("href")).ToList();

    Console.Write($"\r{new string(' ', 120)}\r");
    Console.WriteLine($"\nFound {userUrls.Count} unique online users to search through across {page - 1} pages.");

    TimeSpan estimatedScanTime = TimeSpan.FromSeconds(userUrls.Count * 4);
    int minutes = (int)Math.Floor(estimatedScanTime.TotalMinutes);
    int seconds = estimatedScanTime.Seconds;

    string result = "Estimated search time: ";
    if (minutes > 0) result += $"{minutes} {(minutes == 1 ? "minute" : "minutes")} and ";
    result += $"{seconds} {(seconds == 1 ? "second" : "seconds")}.";

    Console.WriteLine(result);

    if (userUrls.Count == 0)
    {
        Console.WriteLine("No users found. Aborting...");
        return;
    }

    await ProcessProfileBatchAsync(userUrls, httpClient, context);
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
    //Console.WriteLine($"\n[Page {pageNumber}] Fetching feed directory...");

    try
    {
        return await client.GetStringAsync(url);
    }
    catch (TaskCanceledException)
    {
        Console.WriteLine($"\n[TIMEOUT] Directory page {pageNumber} timed out.");
        return null;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"\n[ERROR] Failed to fetch directory page {pageNumber}: {ex.Message}");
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
    int total = urls.Count;
    int barWidth = 20;

    for (int i = 0; i < total; i++)
    {
        var url = urls[i];
        string? href = url.GetAttribute("href");
        if (string.IsNullOrEmpty(href)) continue;

        int currentProgress = i + 1;
        double percentage = (double)currentProgress / total;
        int chunksToDraw = (int)(percentage * barWidth);
        int percentInt = (int)(percentage * 100);

        string shortHref = href.Length > 40 ? href.Substring(0, 37) + "..." : href;

        Console.Write("\rReading profiles...  [");

        WriteWithColor(new string('#', chunksToDraw), ConsoleColor.DarkGreen);

        WriteWithColor(new string('_', barWidth - chunksToDraw), ConsoleColor.White);

        string remainingText = $"] {percentInt}% ({currentProgress} / {total}) | Current: {shortHref}";
        Console.Write(remainingText.PadRight(120 - (21 + barWidth + remainingText.Length)));

        await IntoduceRandomDelayAsync();
        await TryScanProfileAsync(SPACEHEY_BASE_URL + href, client, ctx);
    }

    Console.Write($"\r{new string(' ', 120)}\r");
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


        Console.Write($"\r{new string(' ', 120)}\r");
        WriteWithColor("[MATCH] ", ConsoleColor.Blue);
        Console.WriteLine($"Profile found: {profileUrl} [{matchedKeyword}]");
    }
    catch (TaskCanceledException)
    {
        Console.Write($"\r{new string(' ', 120)}\r");

        WriteWithColor("[TIMEOUT] ", ConsoleColor.DarkCyan);
        Console.WriteLine($"Request to {profileUrl} hung and was dropped.");
    }
    catch (Exception ex)
    {
        Console.Write($"\r{new string(' ', 120)}\r");

        WriteWithColor("[ERROR] ", ConsoleColor.DarkBlue);
        Console.WriteLine($"Scanning {profileUrl} failed: {ex.Message}");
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

void WriteWithColor(string text, ConsoleColor color)
{
    Console.ForegroundColor = color;
    Console.Write(text);
    Console.ResetColor(); // Crucial so subsequent prints aren't permanently colored
}

#endregion
