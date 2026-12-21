using System.Text.Json;
using JamulaMbr;

if (FakeGhEntrypoint.IsFixtureProcess)
{
    Environment.ExitCode = await FakeGhEntrypoint.RunAsync(args);
    return;
}

var tests = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + name);
    tests++;
    Console.WriteLine("PASS: " + name);
}
var month = ReviewMonth.Parse("2026-11");
var now = DateTimeOffset.Parse("2026-11-02T03:00:00Z");
Check(month.Start == DateTimeOffset.Parse("2026-11-01T00:00:00Z") &&
    month.End == DateTimeOffset.Parse("2026-12-01T00:00:00Z"), "UTC month boundaries");
foreach (var value in new[] { "../2026-11", "2026-13", "2026-1", "2026-11&repo=x", "9999-12", "" })
{
    try { ReviewMonth.Parse(value); throw new InvalidOperationException("Accepted bad month."); }
    catch (ArgumentException) { Check(true, "reject month " + value); }
}
Check(month.Contains(month.Start, now) && !month.Contains(month.End, now) &&
    !month.Contains(now.AddSeconds(1), now) && !month.Contains(month.Start.AddTicks(-1), now), "half-open UTC filtering");
Check(month.Contains(DateTimeOffset.Parse("2026-10-31T18:00:00-07:00"), now), "Pacific timestamp converted to UTC month");
Check(ReviewMonth.Parse("2000-01").Start.Year == 2000 &&
    ReviewMonth.Parse("9998-12").End == DateTimeOffset.Parse("9999-01-01T00:00:00Z"),
    "ReviewMonth_MinimumAndMaximumYears_AreAccepted");
Expect<ArgumentException>(() => ReviewMonth.Parse("1999-12"), "ReviewMonth_BelowMinimumYear_IsRejected");
var leap = ReviewMonth.Parse("2024-02");
Check((leap.End - leap.Start).TotalDays == 29 &&
    leap.Contains(leap.End.AddTicks(-1), leap.End) &&
    !leap.Contains(leap.End, leap.End), "ReviewMonth_LeapDayAndExclusiveEnd_ArePreserved");
Check(month.Contains(now, now) && !month.Contains(null, now) &&
    !month.Contains(now.AddTicks(1), now), "ReviewMonth_ObservationBoundaryAndNull_AreFiltered");

void Expect<TException>(Action action, string name) where TException : Exception
{
    try { action(); }
    catch (TException) { Check(true, name); return; }
    throw new InvalidOperationException("FAIL: " + name + ": expected " + typeof(TException).Name);
}

var visited = new List<int>();
var pages = await GitHub.ReadPagesAsync(page =>
{
    visited.Add(page);
    return Task.FromResult(JsonSerializer.Serialize(Enumerable.Range(0, page <= 2 ? 100 : 1)));
});
Check(pages.Count == 201 && visited.SequenceEqual([1, 2, 3]), "pagination visits every page");
try
{
    await GitHub.ReadPagesAsync(page => page == 1
        ? Task.FromResult(JsonSerializer.Serialize(Enumerable.Range(0, 100)))
        : throw new IOException("fixture permission denied"));
    throw new InvalidOperationException("Accepted partial pagination.");
}
catch (IOException) { Check(true, "later-page access failure is not a partial success"); }
try
{
    await GitHub.ReadPagesAsync(_ => Task.FromResult("{}"));
    throw new InvalidOperationException("Accepted malformed response.");
}
catch (JsonException) { Check(true, "non-array API response rejected"); }
var emptyPageVisits = new List<int>();
Check((await GitHub.ReadPagesAsync(page =>
{
    emptyPageVisits.Add(page);
    return Task.FromResult("[]");
})).Count == 0 && emptyPageVisits.SequenceEqual([1]), "Pagination_EmptyFirstPage_IsMeasuredZero");
var fullPageVisits = new List<int>();
var fullPageRows = await GitHub.ReadPagesAsync(page =>
{
    fullPageVisits.Add(page);
    return Task.FromResult(page == 1 ? JsonSerializer.Serialize(Enumerable.Range(1, 100)) : "[]");
});
Check(fullPageVisits.SequenceEqual([1, 2]) && fullPageRows.Count == 100 &&
    fullPageRows[0].GetInt32() == 1 && fullPageRows[^1].GetInt32() == 100,
    "Pagination_ExactFullPage_RequiresEmptyTerminalPageAndRetainsClonedValues");
int cappedVisits = 0;
try
{
    await GitHub.ReadPagesAsync(page =>
    {
        cappedVisits++;
        return Task.FromResult(JsonSerializer.Serialize(Enumerable.Range(0, 100)));
    });
    throw new Exception("Accepted incomplete capped response.");
}
catch (InvalidOperationException error)
{
    Check(cappedVisits == 200 && error.Message.Contains("completeness cannot be established", StringComparison.Ordinal),
        "Pagination_SafetyLimit_RejectsIncompleteTwoHundredPages");
}
try
{
    await GitHub.ReadPagesAsync(page => Task.FromResult(page == 1
        ? JsonSerializer.Serialize(Enumerable.Range(0, 100)) : "{broken"));
    throw new Exception("Accepted malformed later page.");
}
catch (JsonException) { Check(true, "Pagination_MalformedLaterPage_DoesNotReturnPartialRows"); }

WorkItem Item(int n, string state, string? reason = null, DateTimeOffset? closed = null, DateTimeOffset? merged = null) =>
    new(n, "<img src=x onerror=alert(1)> & \"fixture\"", "javascript:alert(1)", state, reason,
        month.Start.AddDays(-1), closed, merged, false);
var source = new SourceResult([
    Item(1, "open"),
    Item(2, "closed", closed: month.Start.AddHours(2), merged: month.Start.AddHours(2)),
    Item(3, "closed", closed: month.Start.AddHours(4)),
    Item(4, "closed", closed: month.Start.AddSeconds(-1), merged: month.Start.AddSeconds(-1)),
    Item(5, "closed", closed: month.End, merged: month.End)
], "ok", "fixture");
var pulls = Metrics.Summarize(source, month, now, true);
Check(pulls.Active?.Single().Number == 1 && pulls.Completed?.Single().Number == 2 &&
    pulls.OtherClosed?.Single().Number == 3, "merged versus closed-unmerged; current backlog");
Check(pulls.MedianMergeHours == 26 && pulls.MergeSampleSize == 1, "open-to-merge median and sample size");
var issues = Metrics.Summarize(new([
    Item(1, "open"), Item(2, "closed", "completed", month.Start),
    Item(3, "closed", "not_planned", month.Start), Item(4, "closed", null, month.Start),
    Item(5, "open", "completed", month.Start)
], "ok", ""), month, now, false);
Check(issues.Active?.Count == 2 && issues.Completed?.Single().Number == 2 &&
    issues.OtherClosed?.Count == 2, "completed versus not-planned, missing reason and reopened");
Check(issues.Active?.Any(x => x.Number == 5) == true &&
    issues.Completed?.Any(x => x.Number == 5) == false &&
    issues.OtherClosed?.Any(x => x.Number == 5) == false,
    "Metrics_ReopenedCompletedIssue_RemainsActiveAndNotCompleted");
var missing = Metrics.Summarize(new(null, "unavailable", ""), month, now, true);
Check(missing.Active is null && missing.Completed is null && missing.MedianMergeHours is null, "missing access remains unknown");
var empty = Metrics.Summarize(new([], "ok", ""), month, now, true);
Check(empty.Active?.Count == 0 && empty.MedianMergeHours is null, "true zero versus no merge sample");
WorkItem Merged(int number, int hours) => Item(number, "closed",
    closed: month.Start.AddMinutes(number), merged: month.Start.AddMinutes(number)) with
    { CreatedAt = month.Start.AddMinutes(number).AddHours(-hours) };
var even = Metrics.Summarize(new([Merged(1, 2), Merged(2, 10), Merged(3, 4), Merged(4, 6)], "ok", ""), month, now, true);
Check(even.MedianMergeHours == 5 && even.MergeSampleSize == 4 &&
    even.Completed!.Select(x => x.Number).SequenceEqual([4, 3, 2, 1]),
    "Metrics_EvenMedian_UsesSortedMiddlePairAndCompletionOrder");
var odd = Metrics.Summarize(new([Merged(1, 2), Merged(2, 10), Merged(3, 4)], "ok", ""), month, now, true);
Check(odd.MedianMergeHours == 4 && odd.MergeSampleSize == 3, "Metrics_OddMedian_UsesSortedMiddleValue");
var orderedBacklog = Metrics.Summarize(new([
    Item(1, "open") with { CreatedAt = month.Start.AddHours(2), Draft = true },
    Item(2, "open") with { CreatedAt = month.Start },
    Item(3, "closed", "not_planned", month.Start.AddHours(1)),
    Item(4, "closed", "not_planned", month.Start.AddHours(2))
], "ok", ""), month, now, false);
Check(orderedBacklog.Active!.Select(x => x.Number).SequenceEqual([2, 1]) &&
    orderedBacklog.OtherClosed!.Select(x => x.Number).SequenceEqual([4, 3]) &&
    orderedBacklog.MedianMergeHours is null && orderedBacklog.MergeSampleSize == 0,
    "Metrics_BacklogAndOtherClosureOrdering_PreserveDraftAndNoIssueMergeSample");
using (var document = JsonDocument.Parse("""
[
  {"number":7,"title":null,"state":null,"state_reason":"completed","created_at":"2026-10-31T18:00:00-07:00","closed_at":null,"merged_at":"2026-11-01T02:00:00Z","draft":true,"pull_request":{},"html_url":"javascript:alert(1)"},
  {"number":7,"title":"duplicate","state":"open","created_at":"2026-11-01T00:00:00Z","draft":false},
  {"number":8,"title":"second","state":"open","created_at":"2026-11-01T00:00:00Z"}
]
"""))
{
    var rows = Metrics.ReadItems(document.RootElement.EnumerateArray(), true);
    Check(rows.Count == 2 && rows[0].Number == 7 && rows[0].Title == "" && rows[0].State == "" &&
        rows[0].Reason == "completed" && rows[0].Draft && rows[0].ClosedAt is null &&
        rows[0].MergedAt == DateTimeOffset.Parse("2026-11-01T02:00:00Z") &&
        rows[0].CreatedAt == DateTimeOffset.Parse("2026-11-01T01:00:00Z") &&
        rows[0].Url == $"https://github.com/{GitHub.Repo}/pull/7" &&
        rows[1].Reason is null && rows[1].MergedAt is null && !rows[1].Draft,
        "ReadItems_Pulls_DeduplicateAndPreserveNullableMetadataWithTrustedUrls");
}
using (var document = JsonDocument.Parse("""
[
  {"number":1,"title":"<script>alert(1)</script>","state":"open","created_at":"2026-11-01T00:00:00Z","html_url":"javascript:alert(1)"},
  {"number":2,"pull_request":{}}
]
"""))
{
    var rows = Metrics.ReadItems(document.RootElement.EnumerateArray(), false);
    Check(rows.Count == 1 && rows[0].Url == "https://github.com/Jamula/Jamula-www-Website/issues/1" &&
        rows[0].Title == "<script>alert(1)</script>", "issues exclude PRs and never trust API links");
}
Check(RequestPolicy.Allows("GET", "", "none", "", "127.0.0.1:42") &&
    RequestPolicy.Allows("POST", "http://127.0.0.1:42", "same-origin", "1", "127.0.0.1:42"), "same-origin refresh allowed");
Check(!RequestPolicy.Allows("POST", "https://evil.example", "cross-site", "1", "127.0.0.1:42") &&
    !RequestPolicy.Allows("POST", "", "", "1", "127.0.0.1:42") &&
    !RequestPolicy.Allows("GET", "", "cross-site", "", "127.0.0.1:42") &&
    !RequestPolicy.Allows("POST", "http://127.0.0.1:42", "same-origin", "", "127.0.0.1:42"), "cross-site and simple refresh denied");
foreach (var method in new[] { "GET", "POST" })
{
    foreach (var site in new[] { "cross-site", "same-site" })
        Check(!RequestPolicy.Allows(method, "http://127.0.0.1:42", site, "1", "127.0.0.1:42"),
            $"RequestPolicy_{method}_{site.Replace("-", "")}_IsDenied");
    Check(!RequestPolicy.Allows(method, "http://127.0.0.1:43", "same-origin", "1", "127.0.0.1:42"),
        $"RequestPolicy_{method}_WrongPortOrigin_IsDenied");
}
Check(RequestPolicy.Allows("GET", "http://127.0.0.1:42", "", "", "127.0.0.1:42") &&
    !RequestPolicy.Allows("POST", "http://127.0.0.1:42", "same-origin", "true", "127.0.0.1:42"),
    "RequestPolicy_ExactRefreshHeaderRequiredButNotForGet");

string Billing() => """
{"organization":"Jamula","repository":"Jamula/Jamula-www-Website","product":"Actions",
"timePeriod":{"year":2026,"month":11},"usageItems":[
{"product":"Actions","unitType":"minutes","grossQuantity":798,"netQuantity":0,"netAmount":0},
{"product":"Actions","unitType":"minutes","grossQuantity":2,"netQuantity":1,"netAmount":0.006},
{"product":"Actions","unitType":"gigabyte-hours","grossQuantity":0.5,"netQuantity":0,"netAmount":0}]}
""";
var billing = Costs.ReadActions(Billing(), month, now);
Check(billing.Single(m => m.Key == "actionsRunnerMinutes").Value == 800 &&
    billing.Single(m => m.Key == "actionsBillableMinutes").Value == 1 &&
    billing.Single(m => m.Key == "actionsUsd").Value == 0.006m,
    "Actions sums runner SKUs and separates gross minutes, discounted minutes and net dollars");
Check(billing.All(m => m.Scope == GitHub.Repo && m.AsOf == now && m.CoveredFrom == month.Start &&
    m.CoveredThrough == now && m.Basis == "actual" && m.Source.Contains("repository-filtered")),
    "Actions preserves repository source and month-to-date coverage");
var october = ReviewMonth.Parse("2026-10");
Check(Costs.ReadActions(Billing().Replace("\"month\":11", "\"month\":10"), october, now)
    .All(m => m.CoveredThrough == october.End), "Actions historical coverage stops at month end");
foreach (var (bad, label) in new[]
{
    (Billing().Replace(GitHub.Repo, "other/repo"), "wrong repository"),
    (Billing().Replace("\"organization\":\"Jamula\"", "\"organization\":\"other\""), "wrong organization"),
    (Billing().Replace("\"month\":11", "\"month\":10"), "wrong period"),
    (Billing().Replace("\"year\":2026", "\"year\":2025"), "wrong year"),
    (Billing().Replace("\"month\":11", "\"month\":11,\"day\":1"), "daily instead of monthly"),
    (Billing().Replace("\"product\":\"Actions\"", "\"product\":\"Copilot\""), "wrong report product"),
    (Billing().Replace("\"minutes\"", "\"credits\""), "unknown units"),
    (Billing().Replace("\"netAmount\":0.006", "\"netAmount\":-1"), "negative amount"),
    (Billing().Replace("\"netAmount\":0.006", "\"unexpected\":0.006"), "missing amount"),
    (Billing().Replace("\"netQuantity\":1", "\"netQuantity\":3"), "net exceeds gross"),
    (Billing().Replace("\"grossQuantity\":2", "\"grossQuantity\":-2"), "negative usage"),
    ("""{"organization":"Jamula","repository":"Jamula/Jamula-www-Website","product":"Actions","timePeriod":{"year":2026,"month":11},"usageItems":[]}""", "no usage evidence")
})
{
    try { Costs.ReadActions(bad, month, now); throw new Exception("Accepted unverified billing."); }
    catch (Exception ex) when (ex is JsonException or InvalidOperationException)
    { Check(true, "Actions rejects " + label); }
}
var wrongRowProduct = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
wrongRowProduct["usageItems"]![0]!["product"] = "Copilot";
Expect<JsonException>(() => Costs.ReadActions(wrongRowProduct.ToJsonString(), month, now),
    "Actions_RowWithWrongProduct_IsRejected");
var wrongQuantityType = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
wrongQuantityType["usageItems"]![0]!["grossQuantity"] = "798";
Expect<InvalidOperationException>(() => Costs.ReadActions(wrongQuantityType.ToJsonString(), month, now),
    "Actions_QuantityWithWrongType_IsRejected");
var storageOnly = Costs.ReadActions("""
{"organization":"Jamula","repository":"Jamula/Jamula-www-Website","product":"Actions",
"timePeriod":{"year":2026,"month":11},"usageItems":[
{"product":"Actions","unitType":"gigabyte-hours","grossQuantity":1,"netQuantity":1,"netAmount":0.001}]}
""", month, now);
Check(storageOnly.Count == 1 && storageOnly[0].Key == "actionsUsd", "storage-only report never invents zero runner minutes");
foreach (var field in new[] { "repository", "organization", "product", "timePeriod", "usageItems" })
{
    var root = System.Text.Json.Nodes.JsonNode.Parse(Billing())!.AsObject();
    root.Remove(field);
    Expect<JsonException>(() => Costs.ReadActions(root.ToJsonString(), month, now),
        $"Actions_Missing_{field}_IsRejected");
}
foreach (var (label, json) in new[]
{
    ("NonObjectRoot", "[]"),
    ("NonObjectPeriod", Billing().Replace("\"timePeriod\":{\"year\":2026,\"month\":11}", "\"timePeriod\":[]")),
    ("MissingYear", Billing().Replace("\"year\":2026,", "")),
    ("MissingMonth", Billing().Replace(",\"month\":11", ""))
})
{
    Expect<JsonException>(() => Costs.ReadActions(json, month, now), $"Actions_{label}_IsRejected");
}
var nonArrayUsage = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
nonArrayUsage["usageItems"] = new System.Text.Json.Nodes.JsonObject();
Expect<JsonException>(() => Costs.ReadActions(nonArrayUsage.ToJsonString(), month, now),
    "Actions_NonArrayUsage_IsRejected");
foreach (var field in new[] { "product", "unitType", "grossQuantity", "netQuantity", "netAmount" })
{
    var root = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
    root["usageItems"]![0]!.AsObject().Remove(field);
    Expect<JsonException>(() => Costs.ReadActions(root.ToJsonString(), month, now),
        $"Actions_RowMissing_{field}_IsRejected");
}
var badRow = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
badRow["usageItems"]![0] = null;
Expect<JsonException>(() => Costs.ReadActions(badRow.ToJsonString(), month, now),
    "Actions_NullUsageRow_IsRejected");
var negativeNet = Billing().Replace("\"netQuantity\":1", "\"netQuantity\":-1");
Expect<JsonException>(() => Costs.ReadActions(negativeNet, month, now), "Actions_NegativeNetUsage_IsRejected");
var overflowRows = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
overflowRows["usageItems"]![0]!["netAmount"] = decimal.MaxValue;
overflowRows["usageItems"]![1]!["netAmount"] = decimal.MaxValue;
Expect<OverflowException>(() => Costs.ReadActions(overflowRows.ToJsonString(), month, now),
    "Actions_OverflowedChargeSum_IsRejected");
var emptyCosts = new CostResult("unknown", "Fixture", []);
var automatic = await Costs.CollectAsync(emptyCosts, month, now, read: endpoint =>
{
    Check(endpoint.Contains("repository=Jamula%2FJamula-www-Website&product=actions") &&
        endpoint.Contains("year=2026&month=11"), "Actions request is fixed-repository filtered before fetching");
    return Task.FromResult(Billing());
});
Check(automatic.ActionsStatus == "ok" && automatic.Status == "collected" &&
    automatic.Measurements.Count == 3, "Actions successful collection exposes real measurements");
var denied = await Costs.CollectAsync(emptyCosts, month, now, read: _ => throw new IOException("private account detail"));
Check(denied.ActionsStatus == "unavailable" && denied.Measurements.Count == 0 &&
    !denied.ActionsDetail!.Contains("private account detail"), "Actions access failure stays unknown and sanitizes errors");
var malformedBilling = await Costs.CollectAsync(emptyCosts, month, now, read: _ => Task.FromResult("{}"));
Check(malformedBilling.ActionsStatus == "unavailable" && malformedBilling.Measurements.Count == 0,
    "Actions malformed billing cannot produce success-shaped zero");
var futureCosts = await Costs.CollectAsync(emptyCosts, ReviewMonth.Parse("2026-12"), now,
    read: _ => throw new Exception("Future billing should not be queried."));
Check(futureCosts.ActionsStatus == "not-applicable", "Actions future month makes no billing request");
var atStart = await Costs.CollectAsync(emptyCosts, month, month.Start,
    read: _ => throw new Exception("Period at observation start must not query billing."));
Check(atStart.ActionsStatus == "not-applicable" && atStart.Measurements.Count == 0,
    "Actions_ObservationAtMonthStart_MakesNoRequest");
foreach (var (name, error) in new (string, Exception)[]
{
    ("Win32", new System.ComponentModel.Win32Exception("private account detail")),
    ("Overflow", new OverflowException("private account detail")),
    ("InvalidOperation", new InvalidOperationException("private account detail"))
})
{
    var failed = await Costs.CollectAsync(emptyCosts, month, now, read: _ => throw error);
    Check(failed.ActionsStatus == "unavailable" && failed.Measurements.Count == 0 &&
        !failed.ActionsDetail!.Contains("private account detail", StringComparison.Ordinal),
        $"Actions_{name}Failure_RemainsUnknownAndSanitized");
}
using (var cancellation = new CancellationTokenSource())
{
    cancellation.Cancel();
    try
    {
        await Costs.CollectAsync(emptyCosts, month, now,
            read: _ => throw new OperationCanceledException(cancellation.Token));
        throw new Exception("Cancellation was swallowed.");
    }
    catch (OperationCanceledException error)
    {
        Check(error.CancellationToken == cancellation.Token, "Actions_CallerCancellation_Propagates");
    }
}
var importedCosts = new CostResult("imported", "Fixture", [
    new("aiInputTokens", 100, "actual", "Fixture", GitHub.Repo, now, month.Start, now),
    new("actionsUsd", 999, "actual", "Fixture", GitHub.Repo, now, month.Start, now)]);
var combined = await Costs.CollectAsync(importedCosts, month, now, read: _ => Task.FromResult(Billing()));
Check(combined.Measurements.Single(m => m.Key == "aiInputTokens").Value == 100 &&
    combined.Measurements.Single(m => m.Key == "actionsUsd").Value == 0.006m,
    "automatic billing supersedes matching imported keys without losing AI evidence");
var importedFallback = await Costs.CollectAsync(importedCosts, month, now, read: _ => throw new IOException());
Check(importedFallback.Measurements.SequenceEqual(importedCosts.Measurements) &&
    importedFallback.ActionsStatus == "unavailable", "billing failure preserves explicit imports with source warning");
var invalidImport = await Costs.CollectAsync(emptyCosts with { Status = "invalid" }, month, now,
    read: _ => Task.FromResult(Billing()));
Check(invalidImport.Status == "invalid" && invalidImport.ActionsStatus == "ok",
    "successful billing never hides invalid supplemental import");

var observed = new Snapshot(GitHub.Repo, month.Value, month.Start, month.End, now, now, "Fixture",
    new([], "ok", ""), new([], "ok", ""), empty, empty, automatic);
Check(observed.ExitCode == 0, "CLI complete automatic billing succeeds");
Check((observed with { Costs = denied }).ExitCode == 1, "CLI automatic billing failure returns nonzero");
Check((observed with { Costs = importedFallback }).ExitCode == 1,
    "CLI imported fallback does not conceal automatic source failure");
Check((observed with { Costs = futureCosts }).ExitCode == 0, "CLI future billing not-applicable succeeds");
Check((observed with { Costs = invalidImport }).ExitCode == 1, "CLI invalid cost import returns nonzero");
Check((observed with { PullsSource = new(null, "unavailable", "") }).ExitCode == 1 &&
    (observed with { IssuesSource = new(null, "unavailable", "") }).ExitCode == 1,
    "CLI work-item source failures return nonzero");

var directory = Path.Combine(Path.GetTempPath(), "jamula-mbr-tests-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
try
{
    var snapshotPath = Path.Combine(directory, "snapshot.json");
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    try
    {
        await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            (observed with { Coverage = $"writer-{index}" }).SaveAsync(snapshotPath, options)));
        var saved = JsonSerializer.Deserialize<Snapshot>(await File.ReadAllTextAsync(snapshotPath), options)!;
        Check(saved.Month == month.Value && saved.Coverage.StartsWith("writer-", StringComparison.Ordinal) &&
            saved.Costs.Measurements.Count == 3 && !Directory.EnumerateFiles(directory, "*.tmp").Any(),
            "concurrent snapshot writers publish complete JSON without shared temp files");
        await using (var held = Snapshot.OpenRead(snapshotPath))
        {
            await (observed with { Coverage = "replacement" }).SaveAsync(snapshotPath, options);
            using var reader = new StreamReader(held);
            var oldSnapshot = JsonSerializer.Deserialize<Snapshot>(await reader.ReadToEndAsync(), options)!;
            var replacement = JsonSerializer.Deserialize<Snapshot>(await File.ReadAllTextAsync(snapshotPath), options)!;
            Check(oldSnapshot.Coverage == saved.Coverage && replacement.Coverage == "replacement",
                "open snapshot reader permits replacement and retains complete old observation");
        }
        var previous = await File.ReadAllTextAsync(snapshotPath);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            await observed.SaveAsync(snapshotPath, options, cancelled.Token);
            throw new Exception("Cancelled write succeeded.");
        }
        catch (OperationCanceledException)
        {
            Check(await File.ReadAllTextAsync(snapshotPath) == previous &&
                !Directory.EnumerateFiles(directory, "*.tmp").Any(),
                "cancelled snapshot write preserves saved observation and cleans temp file");
        }
        var occupied = Path.Combine(directory, "occupied");
        Directory.CreateDirectory(occupied);
        try
        {
            try
            {
                await observed.SaveAsync(occupied, options);
                throw new Exception("Moved snapshot over directory.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Check(!Directory.EnumerateFiles(directory, "*.tmp").Any(),
                    "failed snapshot publication surfaces error and cleans temp file");
            }
        }
        finally
        {
            Directory.Delete(occupied);
            File.Delete(occupied + ".lock");
        }
    }
    finally
    {
        File.Delete(snapshotPath);
        File.Delete(snapshotPath + ".lock");
    }
    var path = Path.Combine(directory, "costs.json");
    var cost = await Costs.ReadAsync(path, month, now);
    Check(cost.Status == "unknown" && cost.Measurements.Count == 0, "missing costs unknown, not zero");
    var measurement = new CostMeasurement("aiInputTokens", 120, "actual", "Synthetic fixture",
        GitHub.Repo, now, month.Start, now);
    async Task<CostResult> Import(CostMeasurement value, string? repo = null)
    {
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new CostImport(repo ?? GitHub.Repo, month.Value, [value])));
        return await Costs.ReadAsync(path, month, now);
    }
    var readableImport = await Import(measurement);
    Check(readableImport.Status == "imported" &&
        readableImport.Measurements.Single() == measurement,
        "CostImport_ValidFile_IsImportedWhenUnlocked");
    var originalError = Console.Error;
    using var capturedError = new StringWriter();
    CostResult lockedImport;
    try
    {
        Console.SetError(capturedError);
        await using (var lockedFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            lockedImport = await Costs.ReadAsync(path, month, now);
    }
    finally
    {
        Console.SetError(originalError);
    }
    Check(lockedImport.Status == "invalid" && lockedImport.Measurements.Count == 0 &&
        lockedImport.Detail == "Cost import is unreadable or invalid. Check the README schema and attribution; then refresh." &&
        capturedError.ToString().Trim() == "MBR: cost import rejected (IOException)." &&
        !capturedError.ToString().Contains(path, StringComparison.Ordinal) &&
        !capturedError.ToString().Contains(measurement.Source, StringComparison.Ordinal),
        "CostImport_LockedValidFile_IsInvalidAndSanitized");
    Check((await Import(measurement with { Value = 0 })).Measurements.Single().Value == 0, "documented zero preserved");
    var omittedValue = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(
        new CostImport(GitHub.Repo, month.Value, [measurement with { Key = "aiUsd", Value = 0 }])))!;
    omittedValue["Measurements"]![0]!.AsObject().Remove("Value");
    await File.WriteAllTextAsync(path, omittedValue.ToJsonString());
    Check((await Costs.ReadAsync(path, month, now)).Status == "invalid", "omitted cost amount rejected instead of measured zero");
    Check((await Import(measurement, "other/repo")).Status == "invalid", "cross-repository import rejected");
    Check((await Import(measurement with { Value = -1 })).Status == "invalid", "negative usage rejected");
    Check((await Import(measurement with { Value = 1.5m })).Status == "invalid", "fractional tokens rejected");
    Check((await Import(measurement with { CoveredThrough = month.End })).Status == "invalid", "future coverage rejected");
    Check((await Import(measurement with { CoveredFrom = month.Start.AddDays(-1) })).Status == "invalid", "outside-month coverage rejected");
    Check((await Import(measurement with { Key = "aiUsd", Basis = "estimated" })).Status == "invalid", "unpriced estimate rejected");
    Check((await Import(measurement with { Key = "aiUsd", Basis = "estimated", PricingSource = "Synthetic price", PricingDate = "2026-11-01" })).Status == "imported", "dated estimate accepted");
    foreach (var (label, value) in new (string, CostMeasurement)[]
    {
        ("UnknownKey", measurement with { Key = "totalSpend" }),
        ("UnknownBasis", measurement with { Basis = "guessed" }),
        ("BlankSource", measurement with { Source = " \t " }),
        ("LongSource", measurement with { Source = new string('x', 501) }),
        ("WrongScope", measurement with { Scope = "other/repo" }),
        ("FutureObservation", measurement with { AsOf = now.AddTicks(1) }),
        ("ObservationBeforeCoverage", measurement with { AsOf = now.AddTicks(-1) }),
        ("EmptyCoverage", measurement with { CoveredThrough = month.Start }),
        ("ReversedCoverage", measurement with { CoveredFrom = now, CoveredThrough = month.Start }),
        ("MalformedPricingDate", measurement with { Key = "aiUsd", Basis = "estimated", PricingSource = "price", PricingDate = "yesterday" }),
        ("FuturePricingDate", measurement with { Key = "aiUsd", Basis = "estimated", PricingSource = "price", PricingDate = "2026-11-03" }),
        ("BlankPricingSource", measurement with { Key = "aiUsd", Basis = "estimated", PricingSource = " ", PricingDate = "2026-11-01" })
    })
    {
        var invalid = await Import(value);
        Check(invalid.Status == "invalid" && invalid.Measurements.Count == 0,
            $"CostImport_{label}_IsRejectedWithoutMeasurements");
    }
    var boundaryImport = await Import(measurement with { Source = new string('x', 500) });
    Check(boundaryImport.Status == "imported" && boundaryImport.Measurements.Single().Source.Length == 500 &&
        boundaryImport.Measurements.Single().AsOf == now && boundaryImport.Measurements.Single().CoveredThrough == now,
        "CostImport_ExactSourceAndObservationBoundaries_AreAccepted");
    foreach (var (label, content) in new[]
    {
        ("NullDocument", "null"),
        ("WrongMonth", JsonSerializer.Serialize(new CostImport(GitHub.Repo, "2026-10", [measurement]))),
        ("NullMeasurements", $$"""{"repo":"{{GitHub.Repo}}","month":"2026-11","measurements":null}"""),
        ("NullMeasurement", $$"""{"repo":"{{GitHub.Repo}}","month":"2026-11","measurements":[null]}"""),
        ("DuplicateKey", JsonSerializer.Serialize(new CostImport(GitHub.Repo, month.Value, [measurement, measurement]))),
        ("UnexpectedProperty", $$"""{"repo":"{{GitHub.Repo}}","month":"2026-11","measurements":[],"total":0}""")
    })
    {
        await File.WriteAllTextAsync(path, content);
        var invalid = await Costs.ReadAsync(path, month, now);
        Check(invalid.Status == "invalid" && invalid.Measurements.Count == 0,
            $"CostImport_{label}_IsRejectedWithoutMeasurements");
    }
    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new CostImport(GitHub.Repo, month.Value, [])));
    var noMeasurements = await Costs.ReadAsync(path, month, now);
    Check(noMeasurements.Status == "imported" && noMeasurements.Measurements.Count == 0,
        "CostImport_EmptyMeasurements_DoNotInventTotals");
    using (var cancellation = new CancellationTokenSource())
    {
        cancellation.Cancel();
        try
        {
            await Costs.ReadAsync(path, month, now, cancellation.Token);
            throw new Exception("Import cancellation was swallowed.");
        }
        catch (OperationCanceledException error)
        {
            Check(error.CancellationToken == cancellation.Token, "CostImport_CallerCancellation_Propagates");
        }
    }
    await File.WriteAllTextAsync(path, "{broken");
    Check((await Costs.ReadAsync(path, month, now)).Status == "invalid", "malformed cost file explicitly invalid");

        // M03 public-only MCP operations evidence and coverage readiness tests
        var opsPath = Path.Combine(directory, "mcp-ops.json");
        var missingOps = await OperationsEvidence.ReadAsync(opsPath, month, now);
        Check(missingOps.Status == "unknown" &&
              missingOps.Scope == "public-only" &&
              missingOps.HostingStatus == "local-only" &&
              missingOps.TelemetryStatus == "unknown" &&
              missingOps.QuotaControlStatus == "unknown" &&
              missingOps.ComparablePeriodStatus == "unavailable" &&
              missingOps.Coverage.Status == "unknown" &&
              missingOps.Evidence is null,
            "McpOps_MissingFile_StaysUnknownNeverZeroOrPass");
        Check((observed with { McpOperations = missingOps }).ExitCode == 0,
            "McpOps_UnknownDoesNotFailSnapshotExitCode");

        var commitSha = "0123456789abcdef0123456789abcdef01234567";
        var validOps = new McpOpsImport(
            Repo: GitHub.Repo,
            Month: month.Value,
            Scope: "public-only",
            HostingStatus: "local-only",
            Source: "Offline M03 MCP readiness and coverage gate evidence",
            AsOf: now,
            CoveredFrom: month.Start,
            CoveredThrough: now,
            TelemetryStatus: "verified-offline",
            QuotaControlStatus: "verified-offline",
            ComparablePeriodStatus: "unavailable",
            Coverage: new CoverageEvidence(commitSha, 960, 1000, 185, 200, 9, 9));
        async Task<McpOperationsResult> ReadOpsAsync(McpOpsImport value)
        {
            await File.WriteAllTextAsync(opsPath, JsonSerializer.Serialize(value, options));
            return await OperationsEvidence.ReadAsync(opsPath, month, now);
        }

        var importedOps = await ReadOpsAsync(validOps);
        Check(importedOps.Status == "imported" &&
              importedOps.HostingStatus == "local-only" &&
              importedOps.TelemetryStatus == "verified-offline" &&
              importedOps.QuotaControlStatus == "verified-offline" &&
              importedOps.Coverage.Status == "pass" &&
              importedOps.Coverage.MeetsGate == true &&
              importedOps.Coverage.LinePercent == 96 &&
              importedOps.Coverage.BranchPercent == 92.5 &&
              importedOps.Evidence?.ToolInvocations is null,
            "McpOps_ValidLocalOnlyEvidence_ImportsCoverageAndKeepsLiveSignalsUnknown");

        var liveOps = await ReadOpsAsync(validOps with
        {
            HostingStatus = "hosted-verified",
            ToolInvocations = 42,
            QuotaDenials = 1,
            KillSwitchActivations = 0,
            ProviderErrors = 0,
            InputTokens = 100,
            OutputTokens = 50,
            LatencyP95Ms = 12.5,
            SampleSize = 42,
            TelemetryStatus = "verified-live",
            QuotaControlStatus = "verified-live",
            ComparablePeriodStatus = "equal-duration-prior-month",
            Coverage = null
        });
        Check(liveOps.Status == "imported" &&
              liveOps.HostingStatus == "hosted-verified" &&
              liveOps.TelemetryStatus == "verified-live" &&
              liveOps.ComparablePeriodStatus == "equal-duration-prior-month" &&
              liveOps.Coverage.Status == "unknown" &&
              liveOps.Evidence?.ToolInvocations == 42,
            "McpOps_HostedVerifiedEvidence_ImportsSanitizedAggregatesAndNullCoverage");

        var minimalOps = await ReadOpsAsync(validOps with
        {
            TelemetryStatus = null,
            QuotaControlStatus = null,
            ComparablePeriodStatus = null,
            Coverage = new CoverageEvidence(commitSha, 949, 1000, 180, 200, 9, 8)
        });
        Check(minimalOps.Status == "imported" &&
              minimalOps.TelemetryStatus == "unknown" &&
              minimalOps.QuotaControlStatus == "unknown" &&
              minimalOps.ComparablePeriodStatus == "unavailable" &&
              minimalOps.Coverage.Status == "fail" &&
              minimalOps.Coverage.MeetsGate == false,
            "McpOps_NullControlStatusesDefaultToUnknownAndSubthresholdCoverageFailsGate");

        foreach (var (label, badOps) in new (string, McpOpsImport)[]
        {
            ("WrongRepo", validOps with { Repo = "other/repo" }),
            ("WrongMonth", validOps with { Month = "2026-10" }),
            ("PrivatePortalScope", validOps with { Scope = "private-portal" }),
            ("BadHostingStatus", validOps with { HostingStatus = "unverified" }),
            ("BlankSource", validOps with { Source = "  " }),
            ("LongSource", validOps with { Source = new string('s', 501) }),
            ("FutureAsOf", validOps with { AsOf = now.AddMinutes(1) }),
            ("BeforeMonth", validOps with { CoveredFrom = month.Start.AddHours(-1) }),
            ("AfterMonth", validOps with { CoveredThrough = month.End.AddHours(1) }),
            ("AfterNow", validOps with { CoveredThrough = now.AddMinutes(1), AsOf = now }),
            ("ReversedWindow", validOps with { CoveredFrom = now, CoveredThrough = month.Start }),
            ("AsOfBeforeCoveredThrough", validOps with { AsOf = now.AddMinutes(-1) }),
            ("NegativeInvocations", validOps with { ToolInvocations = -1 }),
            ("NegativeDenials", validOps with { QuotaDenials = -1 }),
            ("NegativeKillSwitches", validOps with { KillSwitchActivations = -1 }),
            ("NegativeProviderErrors", validOps with { ProviderErrors = -1 }),
            ("NegativeInputTokens", validOps with { InputTokens = -1 }),
            ("NegativeOutputTokens", validOps with { OutputTokens = -1 }),
            ("NegativeSampleSize", validOps with { SampleSize = -1 }),
            ("NegativeLatency", validOps with { LatencyP95Ms = -0.1 }),
            ("LocalClaimsLiveTelemetry", validOps with { HostingStatus = "local-only", TelemetryStatus = "verified-live" }),
            ("LocalClaimsLiveQuota", validOps with { HostingStatus = "local-only", QuotaControlStatus = "verified-live" }),
            ("BadTelemetryStatus", validOps with { TelemetryStatus = "green" }),
            ("BadComparableStatus", validOps with { ComparablePeriodStatus = "mtd-vs-full" }),
            ("BadCommitSha", validOps with { Coverage = new CoverageEvidence("short", 95, 100, 90, 100, 1, 1) }),
            ("ZeroLinesValid", validOps with { Coverage = new CoverageEvidence(commitSha, 0, 0, 90, 100, 1, 1) }),
            ("LinesExceedValid", validOps with { Coverage = new CoverageEvidence(commitSha, 101, 100, 90, 100, 1, 1) }),
            ("ZeroBranchesValid", validOps with { Coverage = new CoverageEvidence(commitSha, 95, 100, 0, 0, 1, 1) }),
            ("BranchesExceedValid", validOps with { Coverage = new CoverageEvidence(commitSha, 95, 100, 101, 100, 1, 1) }),
            ("ZeroComponents", validOps with { Coverage = new CoverageEvidence(commitSha, 95, 100, 90, 100, 0, 0) }),
            ("PassingExceedsComponents", validOps with { Coverage = new CoverageEvidence(commitSha, 95, 100, 90, 100, 2, 3) })
        })
        {
            var rejected = await ReadOpsAsync(badOps);
            Check(rejected.Status == "invalid" && rejected.Coverage.Status == "unknown",
                $"McpOps_{label}_IsRejected");
        }

        // Raw JSON checks: null commitSha, unexpected raw prompt field, null document, malformed JSON, locked file
        foreach (var (label, rawJson) in new[]
        {
            ("NullCommitSha", $$$"""{"repo":"{{{GitHub.Repo}}}","month":"2026-11","scope":"public-only","hostingStatus":"local-only","source":"Test","asOf":"2026-11-02T03:00:00Z","coveredFrom":"2026-11-01T00:00:00Z","coveredThrough":"2026-11-02T03:00:00Z","coverage":{"commitSha":null,"linesCovered":95,"linesValid":100,"branchesCovered":90,"branchesValid":100,"componentCount":1,"componentsPassing":1}}"""),
            ("RawPromptField", $$"""{"repo":"{{GitHub.Repo}}","month":"2026-11","scope":"public-only","hostingStatus":"local-only","source":"Test","asOf":"2026-11-02T03:00:00Z","coveredFrom":"2026-11-01T00:00:00Z","coveredThrough":"2026-11-02T03:00:00Z","rawPrompts":["secret"]}"""),
            ("NullJson", "null"),
            ("MalformedJson", "{broken")
        })
        {
            await File.WriteAllTextAsync(opsPath, rawJson);
            var rejected = await OperationsEvidence.ReadAsync(opsPath, month, now);
            Check(rejected.Status == "invalid", $"McpOps_{label}_IsRejected");
            Check((observed with { McpOperations = rejected }).ExitCode == 1,
                $"McpOps_{label}_FailsSnapshotExitCode");
        }

        await File.WriteAllTextAsync(opsPath, "{}");
        await using (var lockedOps = new FileStream(opsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var lockedResult = await OperationsEvidence.ReadAsync(opsPath, month, now);
            Check(lockedResult.Status == "invalid", "McpOps_LockedFile_IsRejected");
        }
        File.Delete(opsPath);
}
finally
{
    File.Delete(Path.Combine(directory, "costs.json"));
    Directory.Delete(directory);
}

var reopenedCompleted = Metrics.Summarize(new([
    Item(71, "open", "completed", month.Start.AddHours(1)),
    Item(72, "closed", "completed", month.Start.AddHours(2)),
    Item(73, "closed", "completed", month.Start.AddHours(3))
], "ok", ""), month, now, false);
Check(reopenedCompleted.Active!.Select(x => x.Number).SequenceEqual([71]) &&
    reopenedCompleted.Completed!.Select(x => x.Number).SequenceEqual([73, 72]) &&
    reopenedCompleted.OtherClosed!.Count == 0,
    "Metrics_ReopenedCompletedIssue_IsActiveButNotDelivered");

var collectedWrongRowProduct = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
collectedWrongRowProduct["usageItems"]![1]!["product"] = "Copilot";
var unverifiedRow = await Costs.CollectAsync(emptyCosts, month, now,
    read: _ => Task.FromResult(collectedWrongRowProduct.ToJsonString()));
Check(unverifiedRow.ActionsStatus == "unavailable" && unverifiedRow.Status == "unknown" &&
    unverifiedRow.Measurements.Count == 0,
    "Actions_WrongRowProduct_RejectsEntireBillingSummary");

var collectedWrongQuantityType = System.Text.Json.Nodes.JsonNode.Parse(Billing())!;
collectedWrongQuantityType["usageItems"]![1]!["netQuantity"] = "private fixture detail";
var invalidQuantity = await Costs.CollectAsync(emptyCosts, month, now,
    read: _ => Task.FromResult(collectedWrongQuantityType.ToJsonString()));
Check(invalidQuantity.ActionsStatus == "unavailable" && invalidQuantity.Measurements.Count == 0 &&
    !invalidQuantity.ActionsDetail!.Contains("private fixture detail", StringComparison.Ordinal),
    "Actions_WrongQuantityType_IsUnavailableAndSanitized");

var lockedImportPath = Path.Combine(Path.GetTempPath(), "jamula-mbr-locked-" + Guid.NewGuid().ToString("N") + ".json");
try
{
    await File.WriteAllTextAsync(lockedImportPath, "{}");
    using var lockedImport = new FileStream(lockedImportPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    var unreadable = await Costs.ReadAsync(lockedImportPath, month, now);
    Check(unreadable.Status == "invalid" && unreadable.Measurements.Count == 0 &&
        !unreadable.Detail.Contains(lockedImportPath, StringComparison.Ordinal),
        "CostImport_UnreadableFile_IsInvalidAndSanitized");
}
finally
{
    File.Delete(lockedImportPath);
}

// M04 zero-PAN 3-way payment reconciliation verifier tests (#187, #193)
await VerifyM04PaymentReconciliationAsync(Check);
await VerifyM08PaymentRehearsalAsync(Check);

await MbrIntegrationTests.RunAsync(Check);
Console.WriteLine($"{tests} offline fixture checks passed.");

static async Task VerifyM08PaymentRehearsalAsync(Action<bool, string> check)
{
    var fixturePath = Path.Combine(AppContext.BaseDirectory, "payment-rehearsal.fixture.json");
    var raw = await File.ReadAllTextAsync(fixturePath);
    var fixture = JsonSerializer.Deserialize<HostedPaymentRehearsalImport>(raw,
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    string Json(HostedPaymentRehearsalImport import) => JsonSerializer.Serialize(import, options);
    var clean = OperationsEvidence.VerifyPaymentRehearsalJson(raw);
    check(clean.OfflineChecksPassed && clean.Status == "offline_checks_passed" &&
        clean.AccessibilityEvidenceStatus == "not_tested" && clean.CheckoutCompletions == 1 &&
        clean.ReplayObservations == 1 && clean.ReplayDisposition == "replay_ignored_no_second_payment" &&
        clean.Reconciliation!.Reconciled && clean.Reconciliation.Summary.SettledProcessorItemCount == 3 &&
        clean.Reconciliation.Summary.BankDepositTotal == 76.80m,
        "M08Rehearsal_InvoiceLinkPendingReplayRefundDisputeCancellationAndThreeWay_OfflineFixturePasses");

    var replay = fixture.Observations[3];
    var sameReplay = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [.. fixture.Observations, replay with { EventId = replay.ReplayOf }]
    }));
    check(sameReplay.OfflineChecksPassed && sameReplay.CheckoutCompletions == 1 && sameReplay.ReplayObservations == 2 &&
        sameReplay.Reconciliation!.Summary.SettledProcessorItemCount == 3,
        "M08Rehearsal_RepeatedSameEvent_DoesNotDoubleRecordPayment");

    bool Has(HostedPaymentRehearsalImport import, string code) =>
        OperationsEvidence.VerifyPaymentRehearsalJson(Json(import)).QuarantinedExceptions.Any(item => item.Code == code);
    check(Has(fixture with { PaymentLink = fixture.PaymentLink with { ConfiguredPaymentLimit = null } }, "payment_link_limit") &&
        Has(fixture with { PaymentLink = fixture.PaymentLink with { ConfiguredPaymentLimit = 0 } }, "payment_link_limit") &&
        Has(fixture with { PaymentLink = fixture.PaymentLink with { ConfiguredPaymentLimit = 2 } }, "payment_link_limit"),
        "M08Rehearsal_MissingOrReusableLimit_IsQuarantined");
    check(Has(fixture with { PaymentLink = fixture.PaymentLink with { FixedAmount = false } }, "payment_link_scope") &&
        Has(fixture with { PaymentLink = fixture.PaymentLink with { CustomerSpecific = false } }, "payment_link_scope") &&
        Has(fixture with { PaymentLink = fixture.PaymentLink with { PrivateDelivery = false } }, "payment_link_scope"),
        "M08Rehearsal_UnfixedPublicOrSharedLink_IsQuarantined");
    var checkout = fixture.Observations[0];
    var replacement = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [.. fixture.Observations, checkout with { EventId = "evt_replacement", PaymentId = "ch_replacement" }]
    }));
    check(!replacement.OfflineChecksPassed && replacement.CheckoutCompletions == 2 &&
        replacement.ReplayDisposition == "replacement_checkout_quarantined" &&
        replacement.QuarantinedExceptions.Any(item => item.Code == "replacement_checkout"),
        "M08Rehearsal_ReplacementCheckoutWhilePending_IsQuarantined");
    check(Has(fixture with { Observations = [.. fixture.Observations.Where(item => item.Kind != "payment_settled")] }, "payment_link_evidence") &&
        Has(fixture with { Observations = [fixture.Observations[0], fixture.Observations[2], fixture.Observations[1], fixture.Observations[4]] }, "second_visit_order") &&
        Has(fixture with { Observations = [fixture.Observations[1], fixture.Observations[0], fixture.Observations[2], fixture.Observations[4]] }, "link_deactivation_order") &&
        Has(fixture with { Observations = [fixture.Observations[0], fixture.Observations[1], fixture.Observations[2],
            fixture.Observations[4] with { PaymentId = "ch_replacement" }] }, "payment_settlement"),
        "M08Rehearsal_MissingSettlementWrongPaymentOrWrongOrder_IsQuarantined");
    check(Has(fixture with { Observations = [checkout, fixture.Observations[1], fixture.Observations[2],
        fixture.Observations[3] with { ReplayOf = "evt_unseen" }, fixture.Observations[4]] }, "invalid_replay") &&
        Has(fixture with { Observations = [checkout, fixture.Observations[1], fixture.Observations[2],
            fixture.Observations[3] with { PaymentId = "ch_replacement" }, fixture.Observations[4]] }, "invalid_replay") &&
        Has(fixture with { Observations = [checkout, fixture.Observations[1], fixture.Observations[2],
            fixture.Observations[3] with { SettlementState = "settled" }, fixture.Observations[4]] }, "invalid_replay"),
        "M08Rehearsal_ReplayMustMatchOriginalEventPaymentAndState");
    var invalidReplay = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [checkout, fixture.Observations[1], fixture.Observations[2], replay,
            replay with { EventId = "evt_invalid", ReplayOf = "evt_unseen" }, fixture.Observations[4]]
    }));
    check(!invalidReplay.OfflineChecksPassed && invalidReplay.ReplayObservations == 2 &&
        invalidReplay.ReplayDisposition == "invalid_replay_quarantined" &&
        invalidReplay.QuarantinedExceptions.Single().Code == "invalid_replay",
        "M08Rehearsal_InvalidReplayAfterValidReplay_NeverReportsSafeIgnore");
    var wrongScopeReplay = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [checkout, fixture.Observations[1], fixture.Observations[2],
            replay with { InvoiceId = "inv_other" }, fixture.Observations[4]]
    }));
    check(!wrongScopeReplay.OfflineChecksPassed && wrongScopeReplay.ReplayDisposition == "invalid_replay_quarantined" &&
        wrongScopeReplay.QuarantinedExceptions.Any(item => item.Code == "invalid_replay") &&
        wrongScopeReplay.QuarantinedExceptions.Any(item => item.Code == "payment_link_scope"),
        "M08Rehearsal_ReplayForWrongInvoice_IsInvalidAndQuarantined");
    var earlyReplay = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [replay, .. fixture.Observations.Where(item => item.ReplayOf is null)]
    }));
    check(!earlyReplay.OfflineChecksPassed && earlyReplay.ReplayDisposition == "invalid_replay_quarantined",
        "M08Rehearsal_ReplayBeforeCheckout_IsInvalid");
    var missingReplayState = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [checkout with { SettlementState = null }, fixture.Observations[1], fixture.Observations[2],
            replay with { SettlementState = null }, fixture.Observations[4]]
    }));
    check(!missingReplayState.OfflineChecksPassed && missingReplayState.ReplayDisposition == "invalid_replay_quarantined" &&
        missingReplayState.QuarantinedExceptions.Any(item => item.Code == "checkout_evidence"),
        "M08Rehearsal_ReplayCannotValidateMissingOriginalState");
    var cancellation = fixture.Cancellation!;
    check(Has(fixture with { Cancellation = cancellation with { InvoiceId = fixture.PaymentLink.InvoiceId } }, "cancellation_scope") &&
        Has(fixture with { Cancellation = cancellation with { InvoiceState = "paid" } }, "cancellation_controls") &&
        Has(fixture with { Cancellation = cancellation with { LinkState = "active" } }, "cancellation_controls") &&
        Has(fixture with { Cancellation = cancellation with { RemainingUnpaidInvoices = 1 } }, "cancellation_controls") &&
        Has(fixture with { Cancellation = cancellation with { PortalCanStartPayment = true } }, "cancellation_controls") &&
        Has(fixture with { Cancellation = cancellation with { SubscriptionState = "paused" } }, "cancellation_controls"),
        "M08Rehearsal_SettledInvoiceOrRemainingPayableShutdownPath_IsQuarantined");
    check(Has(fixture with { Cancellation = cancellation with { InvoiceStateBeforeCancellation = "paid" } }, "cancellation_unpaid") &&
        Has(fixture with { Cancellation = cancellation with { InvoiceStateBeforeCancellation = "void" } }, "cancellation_unpaid") &&
        Has(fixture with { Cancellation = cancellation with { InvoiceStateBeforeCancellation = "draft" } }, "cancellation_unpaid") &&
        !Has(fixture with { Cancellation = cancellation with { InvoiceStateBeforeCancellation = "uncollectible" } }, "cancellation_unpaid") &&
        !Has(fixture with { Cancellation = cancellation with { InvoiceStateBeforeCancellation = "unpaid" } }, "cancellation_unpaid"),
        "M08Rehearsal_CancellationRequiresExplicitUnpaidStartingState");
    var fallback = fixture.Fallback!;
    var failedFallback = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Fallback = fallback with { ScreenReaderStatus = "failed" }
    }));
    check(!failedFallback.OfflineChecksPassed && failedFallback.AccessibilityEvidenceStatus == "operator_reported_failed" &&
        failedFallback.QuarantinedExceptions.Any(item => item.Code == "fallback_accessibility") &&
        Has(fixture with { Fallback = fallback with { SameTerms = false } }, "fallback_controls") &&
        Has(fixture with { Fallback = fallback with { AvailableBeforePayment = false } }, "fallback_controls"),
        "M08Rehearsal_FallbackFailureOrUnequalTerms_IsQuarantined");
    var passedFallback = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Fallback = fallback with { KeyboardStatus = "passed", ScreenReaderStatus = "passed" }
    }));
    check(passedFallback.OfflineChecksPassed && passedFallback.AccessibilityEvidenceStatus == "operator_reported_passed",
        "M08Rehearsal_OperatorReportedAccessibility_IsNotIndependentlyProven");
    var records = fixture.Reconciliation!;
    var duplicateExport = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Reconciliation = records with { ProcessorItems = [.. records.ProcessorItems, records.ProcessorItems[0]] }
    }));
    check(!duplicateExport.OfflineChecksPassed &&
        duplicateExport.QuarantinedExceptions.Any(item => item.Code == "duplicate_processor_transaction") &&
        duplicateExport.Reconciliation!.Summary.SettledProcessorItemCount == 3,
        "M08Rehearsal_ReplayedExportQuarantinesWithoutDoubleCounting");
    var missingLinkage = records.ProcessorItems[0] with { InvoiceId = "inv_other" };
    check(Has(fixture with { Reconciliation = records with { ProcessorItems = [missingLinkage, .. records.ProcessorItems.Skip(1)] } },
        "reconciliation_payment_link"), "M08Rehearsal_OriginalPaymentMustTieToInvoice");
    var extraCharge = new ProcessorItemizedRow("ch_fixture_extra", "charge", "settled", "USD", 10.00m, 0.00m,
        records.ProcessorItems[0].OccurredAtUtc.AddMinutes(10), PayoutId: "po_fixture_extra", InvoiceId: fixture.PaymentLink.InvoiceId);
    var extraPayout = new ProcessorPayout("po_fixture_extra", "settled", "USD", 10.00m, records.Payouts[0].InitiatedAtUtc);
    var extraDeposit = new BankDepositEntry("dep_fixture_extra", "po_fixture_extra", "USD", 10.00m, records.BankDeposits[0].SettledAtUtc);
    var extraLedger = new AccountingLedgerEntry("le_fixture_extra", "invoice_payment", "USD", 10.00m, 0.00m,
        extraCharge.OccurredAtUtc, InvoiceId: fixture.PaymentLink.InvoiceId, ProcessorTransactionId: extraCharge.TransactionId,
        InvoiceAmountDue: 100.00m, AuthorizedMilestonePartial: true);
    var extraRecords = records with
    {
        ProcessorItems = [.. records.ProcessorItems, extraCharge],
        Payouts = [.. records.Payouts, extraPayout],
        BankDeposits = [.. records.BankDeposits, extraDeposit],
        AccountingEntries = [.. records.AccountingEntries, extraLedger]
    };
    var extraSettled = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with { Reconciliation = extraRecords }));
    check(!extraSettled.OfflineChecksPassed && extraSettled.Reconciliation!.Reconciled &&
        extraSettled.QuarantinedExceptions.Single().Code == "reconciliation_payment_link",
        "M08Rehearsal_ExtraSettledChargeForSameInvoice_IsQuarantinedEvenWithCompleteThreeWayTieOut");
    var extraPendingRecords = records with
    {
        ProcessorItems = [.. records.ProcessorItems, extraCharge with { Status = "pending", PayoutId = null }],
        AccountingEntries = [.. records.AccountingEntries, extraLedger with { Kind = "open_invoice", GrossAmount = 100.00m,
            InvoiceAmountDue = null, AuthorizedMilestonePartial = false }]
    };
    var extraPending = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with { Reconciliation = extraPendingRecords }));
    check(!extraPending.OfflineChecksPassed && extraPending.Reconciliation!.Reconciled &&
        extraPending.QuarantinedExceptions.Single().Code == "reconciliation_payment_link",
        "M08Rehearsal_ExtraPendingChargeForSameInvoice_IsQuarantinedEvenWithOpenInvoice");
    var failedCharge = extraCharge with { Status = "failed", PayoutId = null };
    var failedRecords = records with { ProcessorItems = [.. records.ProcessorItems, failedCharge] };
    check(OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with { Reconciliation = failedRecords })).OfflineChecksPassed,
        "M08Rehearsal_FailedChargeForSameInvoice_DoesNotCountAsAnotherPayment");
    var otherInvoiceRecords = records with
    {
        ProcessorItems = [.. records.ProcessorItems, extraCharge with { InvoiceId = "inv_other" }],
        Payouts = [.. records.Payouts, extraPayout],
        BankDeposits = [.. records.BankDeposits, extraDeposit],
        AccountingEntries = [.. records.AccountingEntries, extraLedger with { InvoiceId = "inv_other", InvoiceAmountDue = 10.00m,
            AuthorizedMilestonePartial = false }]
    };
    check(OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with { Reconciliation = otherInvoiceRecords })).OfflineChecksPassed,
        "M08Rehearsal_ChargeForDifferentInvoice_DoesNotCountAsDuplicate");
    var currentPaidCancellation = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Reconciliation = otherInvoiceRecords, Cancellation = cancellation with { InvoiceId = "inv_other" }
    }));
    check(!currentPaidCancellation.OfflineChecksPassed && currentPaidCancellation.Reconciliation!.Reconciled &&
        currentPaidCancellation.QuarantinedExceptions.Single().Code == "cancellation_paid_invoice",
        "M08Rehearsal_CancellationInvoiceWithCurrentSettledCharge_IsQuarantinedEvenWhenThreeWayReconciles");
    var priorPaidCancellation = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Reconciliation = records with { PriorSettledCharges = [new PriorSettledCharge("ch_prior_cancel",
            cancellation.InvoiceId, "USD", 10.00m, PriorRefundedTotal: 10.00m)] }
    }));
    check(!priorPaidCancellation.OfflineChecksPassed && priorPaidCancellation.Reconciliation!.Reconciled &&
        priorPaidCancellation.QuarantinedExceptions.Single().Code == "cancellation_paid_invoice",
        "M08Rehearsal_CancellationInvoiceWithPriorSettledCharge_IsQuarantinedEvenIfRefunded");
    var unrelatedPrior = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Reconciliation = records with { PriorSettledCharges = [new PriorSettledCharge("ch_prior_other", "inv_other", "USD", 10.00m)] }
    }));
    check(unrelatedPrior.OfflineChecksPassed && unrelatedPrior.Reconciliation!.Reconciled,
        "M08Rehearsal_PriorSettledChargeForDifferentInvoice_DoesNotBlockCancellation");
    var withoutReconciliation = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with { Reconciliation = null }));
    check(withoutReconciliation.OfflineChecksPassed && withoutReconciliation.Reconciliation is null,
        "M08Rehearsal_AbsentThreeWayIsNotClaimed");
    var optionalAbsent = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Cancellation = null, Fallback = null, Reconciliation = null,
        Observations = [.. fixture.Observations.Where(item => item.ReplayOf is null)]
    }));
    check(optionalAbsent.OfflineChecksPassed && optionalAbsent.ReplayDisposition == "no_replay_observed" &&
        optionalAbsent.AccessibilityEvidenceStatus == "not_tested",
        "M08Rehearsal_AbsentOptionalEvidenceIsNotClaimed");
    var immediateSettlement = OperationsEvidence.VerifyPaymentRehearsalJson(Json(fixture with
    {
        Observations = [checkout with { SettlementState = "settled" }, fixture.Observations[1], fixture.Observations[2]]
    }));
    check(immediateSettlement.OfflineChecksPassed && immediateSettlement.CheckoutCompletions == 1,
        "M08Rehearsal_ImmediatelySettledCheckoutNeedsNoReplacement");
    check(Has(fixture with { Observations = [checkout with { InvoiceId = "inv_other" }, .. fixture.Observations.Skip(1)] }, "payment_link_scope") &&
        Has(fixture with { Observations = [checkout with { LinkId = "link_other" }, .. fixture.Observations.Skip(1)] }, "payment_link_scope") &&
        Has(fixture with { Observations = [checkout with { SettlementState = "failed" }, .. fixture.Observations.Skip(1)] }, "checkout_evidence") &&
        Has(fixture with { Observations = [checkout with { PaymentId = null }, .. fixture.Observations.Skip(1)] }, "checkout_evidence") &&
        Has(fixture with { Observations = [checkout with { EventId = null }, .. fixture.Observations.Skip(1)] }, "checkout_evidence"),
        "M08Rehearsal_WrongInvoiceLinkOrIncompleteCheckout_IsQuarantined");
    check(Has(fixture with { Fallback = fallback with { KeyboardStatus = "failed" } }, "fallback_accessibility") &&
        Has(fixture with { Cancellation = cancellation with { LinkId = fixture.PaymentLink.LinkId } }, "cancellation_scope"),
        "M08Rehearsal_KeyboardFailureOrSameCancellationLink_IsQuarantined");

    foreach (var invalid in new[]
    {
        "null",
        "{}",
        Json(fixture with { Repo = "other/repo" }),
        Json(fixture with { Environment = "live" }),
        Json(fixture with { Observations = [] }),
        Json(fixture with { Reconciliation = records with { Environment = "sandbox" } }),
        Json(fixture with { PaymentLink = fixture.PaymentLink with { ConfiguredPaymentLimit = -1 } }),
        Json(fixture with { PaymentLink = fixture.PaymentLink with { Currency = "EUR" } }),
        Json(fixture with { Observations = [checkout with { EventId = "bad id" }, .. fixture.Observations.Skip(1)] }),
        Json(fixture with { Observations = [checkout with { PaymentId = "bad id" }, .. fixture.Observations.Skip(1)] }),
        Json(fixture with { Observations = [checkout, fixture.Observations[3] with { ReplayOf = "bad id" }] }),
        Json(fixture with { Cancellation = cancellation with { InvoiceId = "bad id" } }),
        Json(fixture with { Cancellation = cancellation with { LinkId = "bad id" } }),
        Json(fixture with { Cancellation = cancellation with { RemainingUnpaidInvoices = -1 } }),
        Json(fixture with { Cancellation = cancellation with { InvoiceStateBeforeCancellation = "unknown" } }),
        raw.Replace("\"invoiceStateBeforeCancellation\": \"open\",", ""),
        Json(fixture with { Fallback = fallback with { Method = "card" } }),
        Json(fixture with { Fallback = fallback with { KeyboardStatus = "other" } }),
        Json(fixture with { Fallback = fallback with { ScreenReaderStatus = "other" } }),
        raw.Replace("\"configuredPaymentLimit\": 1", "\"configuredPaymentLimit\": 1, \"unexpected\": true"),
        raw.Replace("\"settlementState\": \"pending\"", "\"settlementState\": \"charged\"").Replace("\"kind\": \"checkout_completed\"", "\"kind\": \"unknown\"")
    })
    {
        var rejected = false;
        try { OperationsEvidence.VerifyPaymentRehearsalJson(invalid); }
        catch (JsonException) { rejected = true; }
        check(rejected, "M08Rehearsal_StrictScopeAndSchema_RejectsInvalidInput");
    }

    var guarded = false;
    try { OperationsEvidence.VerifyPaymentRehearsalJson(raw.Replace("inv_fixture_paid", "Bearer " + "fixture_not_a_credential")); }
    catch (InvalidOperationException error)
    {
        guarded = error.Message.Contains("SEV-1", StringComparison.Ordinal) &&
            !error.Message.Contains("fixture_not_a_credential", StringComparison.Ordinal);
    }
    check(guarded, "M08Rehearsal_CredentialGuard_IsSharedAndDoesNotEcho");

    var directory = Path.Combine(Path.GetTempPath(), "jamula-m08-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    try
    {
        var input = Path.Combine(directory, "input.json");
        await File.WriteAllTextAsync(input, raw);
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        start.ArgumentList.Add(typeof(GitHub).Assembly.Location);
        start.ArgumentList.Add("--verify-payment-rehearsal");
        start.ArgumentList.Add(input);
        using var process = System.Diagnostics.Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        using var output = JsonDocument.Parse(await stdout);
        check(process.ExitCode == 0 && (await stderr).Length == 0 &&
            output.RootElement.GetProperty("offlineChecksPassed").GetBoolean() &&
            output.RootElement.GetProperty("accessibilityEvidenceStatus").GetString() == "not_tested",
            "M08Rehearsal_Cli_ExitZeroAndExplicitlyNotTestedExternalEvidence");
        await File.WriteAllTextAsync(input, Json(fixture with { PaymentLink = fixture.PaymentLink with { ConfiguredPaymentLimit = 0 } }));
        var quarantineOut = new StringWriter();
        var quarantineErr = new StringWriter();
        check(await OperationsEvidence.RunVerifyPaymentRehearsalCliAsync(input, options, quarantineOut, quarantineErr) == 1 &&
            quarantineOut.ToString().Contains("payment_link_limit", StringComparison.Ordinal) && quarantineErr.ToString().Length == 0,
            "M08Rehearsal_Cli_QuarantineExitsOneWithStructuredOutput");
        var failureOut = new StringWriter();
        var failureErr = new StringWriter();
        check(await OperationsEvidence.RunVerifyPaymentRehearsalCliAsync(Path.Combine(directory, "missing.json"),
            options, failureOut, failureErr) == 1 && failureOut.ToString().Length == 0 &&
            failureErr.ToString().Contains("M08 payment rehearsal verification failed", StringComparison.Ordinal),
            "M08Rehearsal_Cli_MissingFileFailsClosed");
        await File.WriteAllTextAsync(input, raw.Replace("inv_fixture_paid", "Bearer " + "fixture_not_a_credential"));
        var guardedOut = new StringWriter();
        var guardedErr = new StringWriter();
        check(await OperationsEvidence.RunVerifyPaymentRehearsalCliAsync(input, options, guardedOut, guardedErr) == 1 &&
            guardedOut.ToString().Length == 0 && guardedErr.ToString().Contains("SEV-1", StringComparison.Ordinal) &&
            !guardedErr.ToString().Contains("fixture_not_a_credential", StringComparison.Ordinal),
            "M08Rehearsal_Cli_GuardFailsClosedWithoutEchoing");
    }
    finally { Directory.Delete(directory, recursive: true); }
}

static async Task VerifyM04PaymentReconciliationAsync(Action<bool, string> check)
{
    var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
    var friCutoff = DateTimeOffset.Parse("2026-12-04T23:00:00Z");
    var monCutoff = DateTimeOffset.Parse("2026-12-07T23:00:00Z");
    var satEvent = DateTimeOffset.Parse("2026-12-05T15:30:00Z");
    var monPayoutTime = DateTimeOffset.Parse("2026-12-07T14:00:00Z");
    var monBankTime = DateTimeOffset.Parse("2026-12-07T20:00:00Z");

    // 1. Happy path: contiguous Friday->Monday window (covering weekend), synthetic $76.00 payout tie-out
    // ($100 charge - $3.20 fee - $20.00 retained-fee refund - $0.80 adjustment == $76.00),
    // plus carried-forward pending T+4 ACH charge (open_invoice, not paid), pre-settlement failed ACH return
    // (zero principal clawback, no false ledger reversal), fee-returned refund, credit adjustment, won dispute,
    // authorized milestone partial payment, and in-transit payout.
    var cleanBatch = new PaymentReconciliationImport(
        Repo: GitHub.Repo,
        Environment: "test",
        Currency: "USD",
        PreviousCutoffUtc: friCutoff,
        CurrentCutoffUtc: monCutoff,
        LastReconciledCutoffUtc: friCutoff,
        Payouts:
        [
            new ProcessorPayout("po_20261207_01", "settled", "USD", 76.00m, monPayoutTime),
            new ProcessorPayout("po_20261207_02", "in_transit", "USD", 1230.58m, monPayoutTime)
        ],
        ProcessorItems:
        [
            new ProcessorItemizedRow("ch_1001", "charge", "settled", "USD", 100.00m, 3.20m, satEvent,
                PayoutId: "po_20261207_01", InvoiceId: "inv_1001"),
            new ProcessorItemizedRow("re_1002", "refund", "settled", "USD", -20.00m, 0.00m, satEvent.AddHours(2),
                PayoutId: "po_20261207_01", InvoiceId: "inv_1001", OriginalTransactionId: "ch_1001", RetainsOriginalFee: true),
            new ProcessorItemizedRow("adj_1003", "adjustment", "settled", "USD", -0.80m, 0.00m, satEvent.AddHours(3),
                PayoutId: "po_20261207_01"),
            new ProcessorItemizedRow("ret_ach_nofee", "ach_return", "settled", "USD", 0.00m, 0.00m, satEvent.AddHours(4),
                PayoutId: "po_20261207_01", PriorChargeSettled: false, ReturnDispositionApproved: true),
            new ProcessorItemizedRow("ch_partial_ms", "charge", "settled", "USD", 1250.00m, 5.00m, satEvent.AddHours(5),
                PayoutId: "po_20261207_02", InvoiceId: "inv_1002"),
            new ProcessorItemizedRow("re_fee_ret", "refund", "settled", "USD", -20.00m, -0.58m, satEvent.AddHours(6),
                PayoutId: "po_20261207_02", InvoiceId: "inv_1002", OriginalTransactionId: "ch_partial_ms", RetainsOriginalFee: false),
            new ProcessorItemizedRow("adj_credit", "adjustment", "settled", "USD", 10.00m, 0.00m, satEvent.AddHours(7),
                PayoutId: "po_20261207_02"),
            new ProcessorItemizedRow("dp_won", "dispute", "settled", "USD", 0.00m, 0.00m, satEvent.AddHours(8),
                PayoutId: "po_20261207_02", InvoiceId: "inv_1002", DisputeState: "won"),
            new ProcessorItemizedRow("ret_ach_fee", "ach_return", "settled", "USD", 0.00m, 5.00m, satEvent.AddHours(9),
                PayoutId: "po_20261207_02", InvoiceId: "inv_1003", PriorChargeSettled: false, ReturnDispositionApproved: true),
            new ProcessorItemizedRow("ch_ach_t4_0000000000000", "charge", "pending", "USD", 2500.00m, 5.00m, friCutoff.AddHours(-6),
                InvoiceId: "inv_1004", CarriedForward: true),
            new ProcessorItemizedRow("ch_failed_123456789012345678901", "charge", "failed", "USD", 500.00m, 0.00m, satEvent.AddHours(10),
                InvoiceId: "inv_1005")
        ],
        AccountingEntries:
        [
            new AccountingLedgerEntry("le_1001", "invoice_payment", "USD", 100.00m, 3.20m, satEvent,
                InvoiceId: "inv_1001", ProcessorTransactionId: "ch_1001", InvoiceAmountDue: 100.00m),
            new AccountingLedgerEntry("le_1002", "credit_memo", "USD", 20.00m, 0.00m, satEvent.AddHours(2),
                InvoiceId: "inv_1001", ProcessorTransactionId: "re_1002"),
            new AccountingLedgerEntry("le_1003", "fee_adjustment", "USD", 0.80m, 0.00m, satEvent.AddHours(3),
                ProcessorTransactionId: "adj_1003"),
            new AccountingLedgerEntry("le_1004", "invoice_payment", "USD", 1250.00m, 5.00m, satEvent.AddHours(5),
                InvoiceId: "inv_1002", ProcessorTransactionId: "ch_partial_ms", InvoiceAmountDue: 2500.00m, AuthorizedMilestonePartial: true),
            new AccountingLedgerEntry("le_1005", "credit_memo", "USD", 20.00m, -0.58m, satEvent.AddHours(6),
                InvoiceId: "inv_1002", ProcessorTransactionId: "re_fee_ret"),
            new AccountingLedgerEntry("le_1006", "credit_adjustment", "USD", 10.00m, 0.00m, satEvent.AddHours(7),
                ProcessorTransactionId: "adj_credit"),
            new AccountingLedgerEntry("le_1007", "dispute_clearing", "USD", 0.00m, 0.00m, satEvent.AddHours(8),
                InvoiceId: "inv_1002", ProcessorTransactionId: "dp_won"),
            new AccountingLedgerEntry("le_1008", "fee_adjustment", "USD", 0.00m, 5.00m, satEvent.AddHours(9),
                InvoiceId: "inv_1003", ProcessorTransactionId: "ret_ach_fee"),
            new AccountingLedgerEntry("le_open_1003", "open_invoice", "USD", 2500.00m, 0.00m, satEvent.AddHours(9),
                InvoiceId: "inv_1003"),
            new AccountingLedgerEntry("le_open_1004", "open_invoice", "USD", 2500.00m, 0.00m, friCutoff.AddHours(-6),
                InvoiceId: "inv_1004", ProcessorTransactionId: "ch_ach_t4_0000000000000", CarriedForward: true)
        ],
        BankDeposits:
        [
            new BankDepositEntry("dep_3001", "po_20261207_01", "USD", 76.00m, monBankTime)
        ]);

    var cleanJson = JsonSerializer.Serialize(cleanBatch, jsonOptions);
    var cleanResult = OperationsEvidence.VerifyReconciliationJson(cleanJson);
    check(cleanResult.Reconciled &&
          cleanResult.Status == "reconciled" &&
          cleanResult.QuarantinedExceptions.Count == 0 &&
          cleanResult.Summary.SettledProcessorItemCount == 9 &&
          cleanResult.Summary.PendingProcessorItemCount == 1 &&
          cleanResult.Summary.SettledSignedItemizedNet == 1306.58m &&
          cleanResult.Summary.SettledPayoutTotal == 76.00m &&
          cleanResult.Summary.BankDepositTotal == 76.00m &&
          cleanResult.Summary.OpenDisputeCount == 0,
        "M04Reconciliation_ContiguousWeekendWindowWithPendingAchAndRetainedFeeRefund_ReconcilesCleanly");

    // 2. Initial baseline + post-settlement late ACH return + newly assessed refund fee with retained original fee,
    // prior-period charge anchor, excluded failed refund retry, pending refund on pending charge, and won dispute recovery (+$50 principal, -$15 returned fee => +$65 net)
    var baselineBatch = new PaymentReconciliationImport(
        Repo: GitHub.Repo,
        Environment: "sandbox",
        Currency: "USD",
        PreviousCutoffUtc: friCutoff,
        CurrentCutoffUtc: monCutoff,
        InitialBaseline: true,
        PriorSettledCharges:
        [
            new PriorSettledCharge("ch_prior_0998", "inv_0998", "USD", 100.00m, PriorRefundedTotal: 25.00m)
        ],
        Payouts: [new ProcessorPayout("po_late_ach", "settled", "USD", -2471.50m, monPayoutTime)],
        ProcessorItems:
        [
            new ProcessorItemizedRow("ret_ach_settled_4242424242424243", "ach_return", "settled", "USD", -2500.00m, 15.00m, satEvent,
                PayoutId: "po_late_ach", InvoiceId: "inv_0999", PriorChargeSettled: true, ReturnDispositionApproved: true),
            new ProcessorItemizedRow("re_new_fee", "refund", "settled", "USD", -20.00m, 1.50m, satEvent.AddHours(1),
                PayoutId: "po_late_ach", InvoiceId: "inv_0998", OriginalTransactionId: "ch_prior_0998",
                RetainsOriginalFee: true, NewRefundFeeAssessed: true),
            new ProcessorItemizedRow("dp_won_recovery", "dispute", "settled", "USD", 50.00m, -15.00m, satEvent.AddHours(2),
                PayoutId: "po_late_ach", InvoiceId: "inv_0997", DisputeState: "won"),
            new ProcessorItemizedRow("ch_pend_0996", "charge", "pending", "USD", 80.00m, 2.00m, satEvent.AddHours(3),
                InvoiceId: "inv_0996"),
            new ProcessorItemizedRow("re_pend_0996", "refund", "pending", "USD", -30.00m, 0.00m, satEvent.AddHours(4),
                InvoiceId: "inv_0996", OriginalTransactionId: "ch_pend_0996")
        ],
        AccountingEntries:
        [
            new AccountingLedgerEntry("le_rev_0999", "reversal", "USD", 2500.00m, 15.00m, satEvent,
                InvoiceId: "inv_0999", ProcessorTransactionId: "ret_ach_settled_4242424242424243"),
            new AccountingLedgerEntry("le_cm_0998", "credit_memo", "USD", 20.00m, 1.50m, satEvent.AddHours(1),
                InvoiceId: "inv_0998", ProcessorTransactionId: "re_new_fee"),
            new AccountingLedgerEntry("le_dp_won_0997", "dispute_clearing", "USD", 50.00m, -15.00m, satEvent.AddHours(2),
                InvoiceId: "inv_0997", ProcessorTransactionId: "dp_won_recovery"),
            new AccountingLedgerEntry("le_open_0996", "open_invoice", "USD", 80.00m, 0.00m, satEvent.AddHours(3),
                InvoiceId: "inv_0996", ProcessorTransactionId: "ch_pend_0996")
        ],
        BankDeposits:
        [
            new BankDepositEntry("dep_late_ach", "po_late_ach", "USD", -2471.50m, monBankTime)
        ]);
    var baselineResult = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(baselineBatch, jsonOptions));
    check(baselineResult.Reconciled &&
          baselineResult.Summary.SettledSignedItemizedNet == -2471.50m &&
          baselineResult.Summary.PendingProcessorItemCount == 2,
        "M04Reconciliation_InitialBaselinePriorChargeAssessedRefundFeeAndWonDisputeRecovery_ReconcilesCleanly");

    // Zero-value pre-settlement ACH return with an invalid nonzero linked accounting entry MUST be quarantined, not skipped
    var zeroAchWithBogusPosting = cleanBatch with
    {
        AccountingEntries =
        [
            .. cleanBatch.AccountingEntries,
            new AccountingLedgerEntry("le_bogus_zero_ach", "fee_adjustment", "USD", 0.00m, 25.00m, satEvent.AddHours(4),
                ProcessorTransactionId: "ret_ach_nofee")
        ]
    };
    var zeroAchQuarantined = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(zeroAchWithBogusPosting, jsonOptions));
    check(!zeroAchQuarantined.Reconciled &&
          zeroAchQuarantined.QuarantinedExceptions.Any(item => item.Code == "accounting_amount_or_kind_mismatch" && item.ReferenceId == "le_bogus_zero_ach"),
        "M04Quarantine_ZeroValueAchReturnWithNonzeroAccountingPosting_IsQuarantined");

    // 3. Hard SEV-1 Zero-PAN / CVC / Credential / Email Guard (never echoes raw digits/secrets!)
    foreach (var (label, hostileJson, secretFragment) in new (string, string, string)[]
    {
        ("ContiguousVisaPan", cleanJson.Replace("inv_1001", "4242424242424242"), "4242424242424242"),
        ("HyphenatedPan", cleanJson.Replace("inv_1001", "card-4242-4242-4242-4242"), "4242-4242"),
        ("SpacedAmexPan", cleanJson.Replace("inv_1001", "3782 822463 10005"), "3782 822463"),
        ("AdjacentSuffixPan", cleanJson.Replace("inv_1001", "ch_4242424242424242-1234"), "4242424242424242"),
        ("AdjacentPrefixHyphenatedPan", cleanJson.Replace("inv_1001", "1234-4242-4242-4242-4242"), "4242-4242"),
        ("AdjacentSuffixHyphenatedPan", cleanJson.Replace("inv_1001", "4242-4242-4242-4242-1234"), "4242-4242"),
        ("DoubleDelimiterAdjacentPan", cleanJson.Replace("inv_1001", "1234--4242-4242-4242-4242"), "4242-4242"),
        ("NumericPositivePan", """{"repo":"Jamula/Jamula-www-Website","number":4111111111111111}""", "4111111111111111"),
        ("NumericNegativePan", """{"repo":"Jamula/Jamula-www-Website","number":-4111111111111111}""", "4111111111111111"),
        ("NumericDecimalSuffixPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":4111111111111111.00}""", "4111111111111111"),
        ("NumericRawGroupWithFractionPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":4111111111111111.55}""", "4111111111111111"),
        ("NumericExponentPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":4.111111111111111e15}""", "4111111111111111"),
        ("NumericCentSplitPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":41111111111111.60}""", "41111111111111"),
        ("NumericCentTrailingZeroPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":40000000000000.10}""", "40000000000000"),
        ("QuotedDecimalSuffixPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":"4111111111111111.00"}""", "4111111111111111"),
        ("QuotedExponentPan", """{"repo":"Jamula/Jamula-www-Website","netAmount":"4.111111111111111e15"}""", "4.111111111111111"),
        ("CvcPropertyKey", """{"repo":"Jamula/Jamula-www-Website","cvc":"987"}""", "987"),
        ("CvvPropertyKey", """{"repo":"Jamula/Jamula-www-Website","card_cvv":"654"}""", "654"),
        ("RoutingNumberKey", """{"repo":"Jamula/Jamula-www-Website","routingNumber":"021000021"}""", "021000021"),
        ("AccountNumberKey", """{"repo":"Jamula/Jamula-www-Website","accountNumber":"999888777"}""", "999888777"),
        ("ExactPanKey", """{"repo":"Jamula/Jamula-www-Website","pan":"masked"}""", "masked"),
        ("StripeLiveKey", cleanJson.Replace("inv_1001", "sk_" + "live_fixture_token"), "fixture_token"),
        ("InlineCvvAssignment", cleanJson.Replace("inv_1001", "note_cvv=321"), "321"),
        ("RawCustomerEmail", cleanJson.Replace("inv_1001", "payer@client.example"), "payer@client.example")
    })
    {
        InvalidOperationException? caught = null;
        try
        {
            OperationsEvidence.VerifyReconciliationJson(hostileJson);
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        check(caught is not null &&
              caught.Message.Contains("SEV-1", StringComparison.Ordinal) &&
              caught.Message.Contains("quarantine", StringComparison.OrdinalIgnoreCase) &&
              !caught.Message.Contains(secretFragment, StringComparison.Ordinal),
            $"M04Sev1Guard_{label}_FailsClosedWithoutEchoingSecret");
    }

    // 4. Quarantine exception coverage: weekend gap, overlap, missing anchor, double-fee refund,
    // false ledger reversal on unsettled ACH, open dispute, bank deposit mismatch/duplicates, etc.
    var quarantineBatch = new PaymentReconciliationImport(
        Repo: GitHub.Repo,
        Environment: "live",
        Currency: "USD",
        PreviousCutoffUtc: DateTimeOffset.Parse("2026-12-07T00:00:00Z"), // Skipped Sat/Sun after Fri cutoff!
        CurrentCutoffUtc: monCutoff,
        LastReconciledCutoffUtc: friCutoff,
        Payouts:
        [
            new ProcessorPayout("po_q1", "settled", "CAD", 500.00m, monCutoff.AddHours(1)),
            new ProcessorPayout("po_q1", "settled", "USD", 500.00m, monPayoutTime),
            new ProcessorPayout("po_intransit", "in_transit", "USD", 50.00m, monPayoutTime),
            new ProcessorPayout("po_missing_bank", "settled", "USD", 100.00m, monPayoutTime)
        ],
        ProcessorItems:
        [
            // Refund double-subtracting retained fee on processor row AND exceeding original charge
            new ProcessorItemizedRow("ch_orig", "charge", "settled", "USD", 100.00m, 0.00m, monPayoutTime,
                PayoutId: "po_missing_bank", InvoiceId: "inv_orig"),
            new ProcessorItemizedRow("ch_orig", "charge", "settled", "USD", 100.00m, 0.00m, monPayoutTime,
                PayoutId: "po_missing_bank", InvoiceId: "inv_orig"),
            new ProcessorItemizedRow("re_double_proc", "refund", "settled", "EUR", -150.00m, 3.20m, friCutoff,
                PayoutId: "po_q1", InvoiceId: "inv_q1", OriginalTransactionId: "ch_orig", RetainsOriginalFee: true),
            // Refund whose accounting credit memo double-records fee (and omits originalTransactionId)
            new ProcessorItemizedRow("re_double_acct", "refund", "settled", "USD", -20.00m, 0.00m, monPayoutTime,
                PayoutId: "po_intransit", InvoiceId: "inv_q2", RetainsOriginalFee: true),
            // Refund with unresolved originalTransactionId
            new ProcessorItemizedRow("re_unresolved", "refund", "settled", "USD", -10.00m, 0.00m, monPayoutTime,
                PayoutId: "po_intransit", InvoiceId: "inv_orig", OriginalTransactionId: "ch_nonexistent"),
            // Charge omitting invoiceId
            new ProcessorItemizedRow("ch_no_inv", "charge", "settled", "USD", 15.00m, 0.00m, monPayoutTime,
                PayoutId: "po_intransit"),
            // Open dispute
            new ProcessorItemizedRow("dp_open", "dispute", "settled", "USD", -50.00m, 15.00m, monPayoutTime,
                InvoiceId: "inv_q3"),
            // Unsettled ACH return with principal clawback + unknown payout
            new ProcessorItemizedRow("ret_unsettled_bad", "ach_return", "settled", "USD", -250.00m, 0.00m, monPayoutTime,
                PayoutId: "po_unknown", InvoiceId: "inv_q4", PriorChargeSettled: false),
            // Pending ACH charge mistakenly placed in a payout and prematurely marked paid + falsely reversed
            new ProcessorItemizedRow("ch_pending_bad", "charge", "pending", "USD", 300.00m, 5.00m, monPayoutTime,
                PayoutId: "po_q1", InvoiceId: "inv_q5", CarriedForward: true),
            // Settled item with duplicate accounting matches
            new ProcessorItemizedRow("ch_dup_acct", "charge", "settled", "USD", 70.00m, 0.00m, monPayoutTime,
                PayoutId: "po_intransit", InvoiceId: "inv_q6"),
            // Settled item with mismatched accounting amount
            new ProcessorItemizedRow("ch_mismatch_acct", "charge", "settled", "USD", 40.00m, 1.00m, monPayoutTime,
                PayoutId: "po_intransit", InvoiceId: "inv_q7")
        ],
        AccountingEntries:
        [
            new AccountingLedgerEntry("le_orig", "invoice_payment", "USD", 100.00m, 0.00m, monPayoutTime,
                InvoiceId: "inv_orig", ProcessorTransactionId: "ch_orig", InvoiceAmountDue: 200.00m, AuthorizedMilestonePartial: false),
            new AccountingLedgerEntry("le_orig", "invoice_payment", "USD", 100.00m, 0.00m, monPayoutTime,
                InvoiceId: "inv_orig", ProcessorTransactionId: "ch_orig", InvoiceAmountDue: 100.00m),
            new AccountingLedgerEntry("le_double_acct", "credit_memo", "GBP", 20.00m, 3.20m, monCutoff.AddHours(2),
                InvoiceId: "inv_q2", ProcessorTransactionId: "re_double_acct"),
            new AccountingLedgerEntry("le_no_inv_both", "invoice_payment", "USD", 15.00m, 0.00m, monPayoutTime,
                ProcessorTransactionId: "ch_no_inv", InvoiceAmountDue: 15.00m),
            new AccountingLedgerEntry("le_false_rev", "reversal", "USD", 250.00m, 0.00m, monPayoutTime,
                InvoiceId: "inv_q4", ProcessorTransactionId: "ret_unsettled_bad"),
            new AccountingLedgerEntry("le_premature", "invoice_payment", "USD", 300.00m, 5.00m, monPayoutTime,
                InvoiceId: "inv_q5", ProcessorTransactionId: "ch_pending_bad", CarriedForward: true),
            new AccountingLedgerEntry("le_unsettled_adj", "credit_adjustment", "USD", 300.00m, 0.00m, monPayoutTime,
                ProcessorTransactionId: "ch_pending_bad"),
            new AccountingLedgerEntry("le_open_wrong_inv", "open_invoice", "USD", 300.00m, 0.00m, monPayoutTime,
                InvoiceId: "inv_wrong", ProcessorTransactionId: "ch_pending_bad"),
            new AccountingLedgerEntry("le_no_txn", "invoice_payment", "USD", 10.00m, 0.00m, monPayoutTime),
            new AccountingLedgerEntry("le_unknown_txn", "invoice_payment", "USD", 10.00m, 0.00m, monPayoutTime,
                ProcessorTransactionId: "ch_missing"),
            new AccountingLedgerEntry("le_dup_1", "invoice_payment", "USD", 70.00m, 0.00m, monPayoutTime,
                InvoiceId: "inv_q6", ProcessorTransactionId: "ch_dup_acct", InvoiceAmountDue: 70.00m),
            new AccountingLedgerEntry("le_dup_2", "invoice_payment", "USD", 70.00m, 0.00m, monPayoutTime,
                InvoiceId: "inv_q6", ProcessorTransactionId: "ch_dup_acct", InvoiceAmountDue: 70.00m),
            new AccountingLedgerEntry("le_wrong_amt", "invoice_payment", "USD", 39.00m, 1.00m, monPayoutTime,
                InvoiceId: "inv_q7", ProcessorTransactionId: "ch_mismatch_acct", InvoiceAmountDue: 39.00m)
        ],
        BankDeposits:
        [
            new BankDepositEntry("dep_q1", "po_q1", "EUR", 499.00m, monPayoutTime.AddHours(-2)),
            new BankDepositEntry("dep_q1", "po_q1", "USD", 500.00m, monBankTime),
            new BankDepositEntry("dep_q1_dup_po", "po_q1", "USD", 500.00m, monBankTime),
            new BankDepositEntry("dep_unknown_po", "po_nonexistent", "USD", 10.00m, friCutoff),
            new BankDepositEntry("dep_intransit", "po_intransit", "USD", 50.00m, monBankTime)
        ]);

    var quarantined = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(quarantineBatch, jsonOptions));
    var codes = quarantined.QuarantinedExceptions.Select(item => item.Code).ToHashSet(StringComparer.Ordinal);
    foreach (var expectedCode in new[]
    {
        "cutoff_window_gap",
        "duplicate_payout_id",
        "currency_mismatch",
        "out_of_window_activity",
        "duplicate_processor_transaction",
        "missing_invoice_reference",
        "missing_original_charge_reference",
        "unresolved_original_charge",
        "refund_invoice_mismatch",
        "refund_double_fee_subtraction",
        "refund_exceeds_original_charge",
        "open_dispute_quarantine",
        "missing_payout_assignment",
        "unsettled_ach_return_principal_clawback",
        "unmatched_processor_payout",
        "invalid_carried_forward_window",
        "unsettled_item_in_payout",
        "payout_itemized_net_mismatch",
        "duplicate_accounting_entry",
        "missing_invoice_amount_due",
        "unauthorized_partial_payment",
        "false_ledger_reversal_on_unsettled_ach",
        "premature_unsettled_payment_posting",
        "unsettled_processor_accounting_posting",
        "unmatched_accounting_entry",
        "missing_accounting_entry",
        "duplicate_accounting_match",
        "accounting_amount_or_kind_mismatch",
        "duplicate_bank_deposit_reference",
        "unmatched_bank_deposit",
        "bank_deposit_for_in_transit_payout",
        "bank_deposit_amount_mismatch",
        "bank_deposit_before_payout_initiation",
        "missing_bank_deposit_for_payout"
    })
    {
        check(codes.Contains(expectedCode), $"M04Quarantine_Emits_{expectedCode}");
    }
    check(!quarantined.Reconciled && quarantined.Status == "quarantined" && quarantined.Summary.OpenDisputeCount == 1,
        "M04Quarantine_MarksResultQuarantinedAndCountsOpenDisputes");

    // Additional window anchor quarantine states: overlap, missing anchor, conflicting initialBaseline
    var overlapResult = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(
        cleanBatch with { LastReconciledCutoffUtc = friCutoff.AddHours(2) }, jsonOptions));
    check(overlapResult.QuarantinedExceptions.Any(item => item.Code == "cutoff_window_overlap"),
        "M04Quarantine_CutoffWindowOverlap_IsQuarantined");

    var missingAnchorResult = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(
        cleanBatch with { LastReconciledCutoffUtc = null, InitialBaseline = false }, jsonOptions));
    check(missingAnchorResult.QuarantinedExceptions.Any(item => item.Code == "missing_prior_cutoff_anchor"),
        "M04Quarantine_MissingPriorCutoffAnchor_IsQuarantined");

    var conflictingBaselineResult = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(
        cleanBatch with { InitialBaseline = true, LastReconciledCutoffUtc = friCutoff }, jsonOptions));
    check(conflictingBaselineResult.QuarantinedExceptions.Any(item => item.Code == "conflicting_initial_baseline"),
        "M04Quarantine_ConflictingInitialBaseline_IsQuarantined");

    // Cumulative refunds ($60 + $60 = $120 > $100 original charge) even when credit memos, payout, and bank tie out
    var cumulativeOverRefundBatch = new PaymentReconciliationImport(
        Repo: GitHub.Repo,
        Environment: "test",
        Currency: "USD",
        PreviousCutoffUtc: friCutoff,
        CurrentCutoffUtc: monCutoff,
        InitialBaseline: true,
        Payouts: [new ProcessorPayout("po_cum_ref", "settled", "USD", -20.00m, monPayoutTime)],
        ProcessorItems:
        [
            new ProcessorItemizedRow("ch_cum_100", "charge", "settled", "USD", 100.00m, 0.00m, satEvent,
                PayoutId: "po_cum_ref", InvoiceId: "inv_cum_100"),
            new ProcessorItemizedRow("re_cum_60a", "refund", "settled", "USD", -60.00m, 0.00m, satEvent.AddHours(1),
                PayoutId: "po_cum_ref", InvoiceId: "inv_cum_100", OriginalTransactionId: "ch_cum_100"),
            new ProcessorItemizedRow("re_cum_60b", "refund", "settled", "USD", -60.00m, 0.00m, satEvent.AddHours(2),
                PayoutId: "po_cum_ref", InvoiceId: "inv_cum_100", OriginalTransactionId: "ch_cum_100")
        ],
        AccountingEntries:
        [
            new AccountingLedgerEntry("le_cum_ch", "invoice_payment", "USD", 100.00m, 0.00m, satEvent,
                InvoiceId: "inv_cum_100", ProcessorTransactionId: "ch_cum_100", InvoiceAmountDue: 100.00m),
            new AccountingLedgerEntry("le_cum_60a", "credit_memo", "USD", 60.00m, 0.00m, satEvent.AddHours(1),
                InvoiceId: "inv_cum_100", ProcessorTransactionId: "re_cum_60a"),
            new AccountingLedgerEntry("le_cum_60b", "credit_memo", "USD", 60.00m, 0.00m, satEvent.AddHours(2),
                InvoiceId: "inv_cum_100", ProcessorTransactionId: "re_cum_60b")
        ],
        BankDeposits: [new BankDepositEntry("dep_cum_ref", "po_cum_ref", "USD", -20.00m, monBankTime)]);
    var cumulativeOverRefundResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(cumulativeOverRefundBatch, jsonOptions));
    check(!cumulativeOverRefundResult.Reconciled &&
          cumulativeOverRefundResult.QuarantinedExceptions.Count(item => item.Code == "refund_exceeds_original_charge") == 2,
        "M04Quarantine_CumulativeSettledRefundsExceedingOriginalCharge_IsQuarantined");

    // Refund referencing a resolved charge belonging to a different invoice must quarantine even if credit memo/payout match
    var wrongRefundInvoiceBatch = cleanBatch with
    {
        ProcessorItems = cleanBatch.ProcessorItems
            .Select(item => item.TransactionId == "re_1002" ? item with { InvoiceId = "inv_1002" } : item)
            .ToList(),
        AccountingEntries = cleanBatch.AccountingEntries
            .Select(entry => entry.EntryId == "le_1002" ? entry with { InvoiceId = "inv_1002" } : entry)
            .ToList()
    };
    var wrongRefundInvoiceResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(wrongRefundInvoiceBatch, jsonOptions));
    check(!wrongRefundInvoiceResult.Reconciled &&
          wrongRefundInvoiceResult.QuarantinedExceptions.Any(item => item.Code == "refund_invoice_mismatch" && item.ReferenceId == "re_1002"),
        "M04Quarantine_RefundInvoiceMismatchAgainstOriginalCharge_IsQuarantined");

    // Omitting invoiceAmountDue on invoice_payment must quarantine rather than bypassing partial-payment checks
    var missingDueBatch = cleanBatch with
    {
        AccountingEntries = cleanBatch.AccountingEntries
            .Select(entry => entry.EntryId == "le_1001" ? entry with { InvoiceAmountDue = null } : entry)
            .ToList()
    };
    var missingDueResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(missingDueBatch, jsonOptions));
    check(!missingDueResult.Reconciled &&
          missingDueResult.QuarantinedExceptions.Any(item => item.Code == "missing_invoice_amount_due" && item.ReferenceId == "le_1001"),
        "M04Quarantine_InvoicePaymentMissingAmountDue_IsQuarantined");

    // Arbitrary credit_adjustment linked to cleanBatch's failed charge must quarantine
    var failedChargeCreditAdjBatch = cleanBatch with
    {
        AccountingEntries =
        [
            .. cleanBatch.AccountingEntries,
            new AccountingLedgerEntry("le_failed_credit_adj", "credit_adjustment", "USD", 500.00m, 0.00m, satEvent.AddHours(10),
                ProcessorTransactionId: "ch_failed_123456789012345678901")
        ]
    };
    var failedChargeCreditAdjResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(failedChargeCreditAdjBatch, jsonOptions));
    check(!failedChargeCreditAdjResult.Reconciled &&
          failedChargeCreditAdjResult.QuarantinedExceptions.Any(item =>
              item.Code == "unsettled_processor_accounting_posting" && item.ReferenceId == "le_failed_credit_adj"),
        "M04Quarantine_CreditAdjustmentLinkedToFailedCharge_IsQuarantined");

    // Settled refund against a still-pending charge must quarantine as unresolved_original_charge
    var settledRefundOnPendingChargeBatch = cleanBatch with
    {
        ProcessorItems = cleanBatch.ProcessorItems
            .Select(item => item.TransactionId == "re_1002"
                ? item with { OriginalTransactionId = "ch_ach_t4_0000000000000", InvoiceId = "inv_1004" }
                : item)
            .ToList(),
        AccountingEntries = cleanBatch.AccountingEntries
            .Select(entry => entry.EntryId == "le_1002" ? entry with { InvoiceId = "inv_1004" } : entry)
            .ToList()
    };
    var settledRefundOnPendingChargeResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(settledRefundOnPendingChargeBatch, jsonOptions));
    check(!settledRefundOnPendingChargeResult.Reconciled &&
          settledRefundOnPendingChargeResult.QuarantinedExceptions.Any(item =>
              item.Code == "unresolved_original_charge" && item.ReferenceId == "re_1002"),
        "M04Quarantine_SettledRefundAgainstPendingCharge_IsQuarantined");

    // Failed refund quarantines period sign-off while staying excluded from cumulative over-refund math
    var failedRefundBatch = baselineBatch with
    {
        ProcessorItems =
        [
            .. baselineBatch.ProcessorItems,
            new ProcessorItemizedRow("re_failed_retry", "refund", "failed", "USD", -90.00m, 0.00m, satEvent.AddMinutes(30),
                InvoiceId: "inv_0998", OriginalTransactionId: "ch_prior_0998")
        ]
    };
    var failedRefundResult = OperationsEvidence.VerifyReconciliationJson(JsonSerializer.Serialize(failedRefundBatch, jsonOptions));
    check(!failedRefundResult.Reconciled &&
          failedRefundResult.QuarantinedExceptions.Single().Code == "failed_refund_quarantine" &&
          failedRefundResult.QuarantinedExceptions.Single().ReferenceId == "re_failed_retry",
        "M04Quarantine_FailedRefundQuarantinesWithoutCountingTowardCumulativeRefundCap");

    // Pre-settlement zero-principal ACH return without CPA/owner disposition must quarantine
    var undispositionedZeroAchBatch = cleanBatch with
    {
        ProcessorItems = cleanBatch.ProcessorItems
            .Select(item => item.TransactionId == "ret_ach_nofee" ? item with { ReturnDispositionApproved = false } : item)
            .ToList()
    };
    var undispositionedZeroAchResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(undispositionedZeroAchBatch, jsonOptions));
    check(!undispositionedZeroAchResult.Reconciled &&
          undispositionedZeroAchResult.QuarantinedExceptions.Single().Code == "ach_return_quarantine",
        "M04Quarantine_ZeroPrincipalAchReturnWithoutDisposition_IsQuarantined");

    // Removing open_invoice evidence for a pending ACH charge must quarantine as missing_open_invoice_for_pending_charge
    var missingPendingOpenInvoiceBatch = cleanBatch with
    {
        AccountingEntries = cleanBatch.AccountingEntries.Where(entry => entry.EntryId != "le_open_1004").ToList()
    };
    var missingPendingOpenInvoiceResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(missingPendingOpenInvoiceBatch, jsonOptions));
    check(!missingPendingOpenInvoiceResult.Reconciled &&
          missingPendingOpenInvoiceResult.QuarantinedExceptions.Single().Code == "missing_open_invoice_for_pending_charge",
        "M04Quarantine_PendingChargeWithoutOpenInvoiceEntry_IsQuarantined");

    // Near-max decimal with .5 cent precision does not throw OverflowException in InspectNumberForPan
    var nearMaxDecimalBatch = cleanBatch with
    {
        Payouts =
        [
            cleanBatch.Payouts[0],
            new ProcessorPayout("po_huge_test", "in_transit", "USD", 800000000000000000000000000.5m, monPayoutTime)
        ]
    };
    var nearMaxDecimalResult = OperationsEvidence.VerifyReconciliationJson(
        JsonSerializer.Serialize(nearMaxDecimalBatch, jsonOptions));
    check(!nearMaxDecimalResult.Reconciled &&
          nearMaxDecimalResult.QuarantinedExceptions.Any(item => item.ReferenceId == "po_huge_test"),
        "M04Guard_NearMaxCentDecimal_DoesNotOverflow");

    // 5. Strict schema & JsonUnmappedMemberHandling.Disallow rejections
    foreach (var (label, invalidJson) in new (string, string)[]
    {
        ("NullRoot", "null"),
        ("OverflowDecimalNumber", """{"repo":"Jamula/Jamula-www-Website","environment":"test","currency":"USD","previousCutoffUtc":"2026-12-04T23:00:00Z","currentCutoffUtc":"2026-12-07T23:00:00Z","payouts":[{"payoutId":"po_1","status":"settled","currency":"USD","netAmount":1e100,"initiatedAtUtc":"2026-12-07T14:00:00Z"}],"processorItems":[],"accountingEntries":[],"bankDeposits":[]}"""),
        ("RefundAssessedFlagWithZeroFee", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "refund", "settled", "USD", -10.00m, 0.00m, satEvent, NewRefundFeeAssessed: true)] }, jsonOptions)),
        ("UnmappedProperty", """{"repo":"Jamula/Jamula-www-Website","environment":"test","currency":"USD","previousCutoffUtc":"2026-12-04T23:00:00Z","currentCutoffUtc":"2026-12-07T23:00:00Z","payouts":[],"processorItems":[],"accountingEntries":[],"bankDeposits":[],"unexpected":true}"""),
        ("WrongRepo", JsonSerializer.Serialize(cleanBatch with { Repo = "other/repo" }, jsonOptions)),
        ("WrongEnvironment", JsonSerializer.Serialize(cleanBatch with { Environment = "staging" }, jsonOptions)),
        ("NonUsdTopCurrency", JsonSerializer.Serialize(cleanBatch with { Currency = "EUR" }, jsonOptions)),
        ("ReversedCutoff", JsonSerializer.Serialize(cleanBatch with { CurrentCutoffUtc = friCutoff }, jsonOptions)),
        ("InvalidPayoutRow", JsonSerializer.Serialize(cleanBatch with { Payouts = [new ProcessorPayout("bad id!", "settled", "USD", 1.00m, monPayoutTime)] }, jsonOptions)),
        ("SubCentAmount", JsonSerializer.Serialize(cleanBatch with { Payouts = [new ProcessorPayout("po_1", "settled", "USD", 1.005m, monPayoutTime)] }, jsonOptions)),
        ("InvalidProcessorKind", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "wire", "settled", "USD", 10.00m, 0.00m, satEvent)] }, jsonOptions)),
        ("PositiveRefundGross", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "refund", "settled", "USD", 10.00m, 0.00m, satEvent)] }, jsonOptions)),
        ("InvalidDisputeState", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "dispute", "settled", "USD", -10.00m, 0.00m, satEvent, DisputeState: "unknown")] }, jsonOptions)),
        ("OpenDisputePositiveGross", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "dispute", "settled", "USD", 10.00m, 0.00m, satEvent, DisputeState: "open")] }, jsonOptions)),
        ("LostDisputeNegativeFee", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "dispute", "settled", "USD", -10.00m, -5.00m, satEvent, DisputeState: "lost")] }, jsonOptions)),
        ("WonDisputeNegativeGross", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "dispute", "settled", "USD", -10.00m, 0.00m, satEvent, DisputeState: "won")] }, jsonOptions)),
        ("WonDisputePositiveFee", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "dispute", "settled", "USD", 10.00m, 5.00m, satEvent, DisputeState: "won")] }, jsonOptions)),
        ("ZeroAdjustment", JsonSerializer.Serialize(cleanBatch with { ProcessorItems = [new ProcessorItemizedRow("tx_1", "adjustment", "settled", "USD", 0.00m, 0.00m, satEvent)] }, jsonOptions)),
        ("InvalidAccountingEntry", JsonSerializer.Serialize(cleanBatch with { AccountingEntries = [new AccountingLedgerEntry("le_1", "invoice_payment", "USD", 10.00m, -1.00m, satEvent)] }, jsonOptions)),
        ("InvalidInvoiceDue", JsonSerializer.Serialize(cleanBatch with { AccountingEntries = [new AccountingLedgerEntry("le_1", "invoice_payment", "USD", 10.00m, 0.00m, satEvent, InvoiceAmountDue: 0m)] }, jsonOptions)),
        ("InvalidBankDeposit", JsonSerializer.Serialize(cleanBatch with { BankDeposits = [new BankDepositEntry("dep_1", " ", "USD", 10.00m, monBankTime)] }, jsonOptions)),
        ("PriorChargeInvalidId", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("bad id!", "inv_1", "USD", 100.00m)] }, jsonOptions)),
        ("PriorChargeInvalidInvoiceId", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "bad inv!", "USD", 100.00m)] }, jsonOptions)),
        ("PriorChargeNonUsd", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "EUR", 100.00m)] }, jsonOptions)),
        ("PriorChargeZeroGross", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "USD", 0.00m)] }, jsonOptions)),
        ("PriorChargeSubCentGross", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "USD", 10.005m)] }, jsonOptions)),
        ("PriorChargeNegativeRefunded", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "USD", 100.00m, PriorRefundedTotal: -0.01m)] }, jsonOptions)),
        ("PriorChargeExcessRefunded", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "USD", 100.00m, PriorRefundedTotal: 100.01m)] }, jsonOptions)),
        ("PriorChargeSubCentRefunded", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "USD", 100.00m, PriorRefundedTotal: 1.005m)] }, jsonOptions)),
        ("PriorChargeCollidesWithInPeriod", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_1001", "inv_1001", "USD", 100.00m)] }, jsonOptions)),
        ("PriorChargeDuplicateId", JsonSerializer.Serialize(cleanBatch with { PriorSettledCharges = [new PriorSettledCharge("ch_p1", "inv_1", "USD", 100.00m), new PriorSettledCharge("ch_p1", "inv_1", "USD", 100.00m)] }, jsonOptions))
    })
    {
        var rejectedSchema = false;
        try
        {
            OperationsEvidence.VerifyReconciliationJson(invalidJson);
        }
        catch (JsonException)
        {
            rejectedSchema = true;
        }
        check(rejectedSchema, $"M04Schema_{label}_ThrowsJsonException");
    }

    // 6. CLI mode (--verify-reconciliation <json-path>) in-process & subprocess verification
    var cliDir = Path.Combine(Path.GetTempPath(), "jamula-mbr-reconcile-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(cliDir);
    try
    {
        var validFile = Path.Combine(cliDir, "clean.json");
        var quarantineFile = Path.Combine(cliDir, "quarantine.json");
        var panFile = Path.Combine(cliDir, "pan.json");
        var decimalPanFile = Path.Combine(cliDir, "decimal-pan.json");
        var quotedExponentPanFile = Path.Combine(cliDir, "quoted-exponent-pan.json");
        var quotedNumberSchemaFile = Path.Combine(cliDir, "quoted-number.json");
        var missingFile = Path.Combine(cliDir, "missing.json");

        await File.WriteAllTextAsync(validFile, cleanJson);
        await File.WriteAllTextAsync(quarantineFile, JsonSerializer.Serialize(quarantineBatch, jsonOptions));
        await File.WriteAllTextAsync(panFile, cleanJson.Replace("inv_1001", "4242424242424242"));
        await File.WriteAllTextAsync(
            decimalPanFile,
            """{"repo":"Jamula/Jamula-www-Website","environment":"test","currency":"USD","previousCutoffUtc":"2026-12-04T23:00:00Z","currentCutoffUtc":"2026-12-07T23:00:00Z","payouts":[{"payoutId":"po_1","status":"settled","currency":"USD","netAmount":4111111111111111.00,"initiatedAtUtc":"2026-12-07T14:00:00Z"}],"processorItems":[],"accountingEntries":[],"bankDeposits":[]}""");
        await File.WriteAllTextAsync(
            quotedExponentPanFile,
            """{"repo":"Jamula/Jamula-www-Website","environment":"test","currency":"USD","previousCutoffUtc":"2026-12-04T23:00:00Z","currentCutoffUtc":"2026-12-07T23:00:00Z","payouts":[{"payoutId":"po_1","status":"settled","currency":"USD","netAmount":"4.111111111111111e15","initiatedAtUtc":"2026-12-07T14:00:00Z"}],"processorItems":[],"accountingEntries":[],"bankDeposits":[]}""");
        await File.WriteAllTextAsync(
            quotedNumberSchemaFile,
            """{"repo":"Jamula/Jamula-www-Website","environment":"test","currency":"USD","previousCutoffUtc":"2026-12-04T23:00:00Z","currentCutoffUtc":"2026-12-07T23:00:00Z","payouts":[{"payoutId":"po_1","status":"settled","currency":"USD","netAmount":"76.00","initiatedAtUtc":"2026-12-07T14:00:00Z"}],"processorItems":[],"accountingEntries":[],"bankDeposits":[]}""");

        var appDll = typeof(GitHub).Assembly.Location;
        async Task<(int ExitCode, string Out, string Err)> InvokeCliAsync(string targetPath)
        {
            var start = new System.Diagnostics.ProcessStartInfo("dotnet")
            {
                WorkingDirectory = cliDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            start.ArgumentList.Add(appDll);
            start.ArgumentList.Add("--verify-reconciliation");
            start.ArgumentList.Add(targetPath);
            using var proc = System.Diagnostics.Process.Start(start)
                ?? throw new InvalidOperationException("Failed to start JamulaMbr CLI.");
            var stdOut = proc.StandardOutput.ReadToEndAsync();
            var stdErr = proc.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await proc.WaitForExitAsync(cts.Token);
            return (proc.ExitCode, await stdOut, await stdErr);
        }

        var okCli = await InvokeCliAsync(validFile);
        using var okDoc = JsonDocument.Parse(okCli.Out);
        check(okCli.ExitCode == 0 &&
              okDoc.RootElement.GetProperty("reconciled").GetBoolean() &&
              okDoc.RootElement.GetProperty("status").GetString() == "reconciled",
            "M04Cli_CleanReconciliation_ExitsZeroWithReconciledJson");

        var qCli = await InvokeCliAsync(quarantineFile);
        using var qDoc = JsonDocument.Parse(qCli.Out);
        check(qCli.ExitCode == 1 &&
              !qDoc.RootElement.GetProperty("reconciled").GetBoolean() &&
              qDoc.RootElement.GetProperty("quarantinedExceptions").GetArrayLength() > 0,
            "M04Cli_QuarantinedReconciliation_ExitsOneWithQuarantinedExceptions");

        var panCli = await InvokeCliAsync(panFile);
        check(panCli.ExitCode == 1 &&
              panCli.Out.Length == 0 &&
              panCli.Err.Contains("SEV-1", StringComparison.Ordinal) &&
              !panCli.Err.Contains("4242424242424242", StringComparison.Ordinal),
            "M04Cli_PanInput_ExitsOneWithSanitizedSev1Guidance");

        var decimalPanCli = await InvokeCliAsync(decimalPanFile);
        check(decimalPanCli.ExitCode == 1 &&
              decimalPanCli.Out.Length == 0 &&
              decimalPanCli.Err.Contains("SEV-1", StringComparison.Ordinal) &&
              !decimalPanCli.Err.Contains("4111111111111111", StringComparison.Ordinal),
            "M04Cli_DecimalPanInput_ExitsOneWithSanitizedSev1Guidance");

        var quotedExponentPanCli = await InvokeCliAsync(quotedExponentPanFile);
        check(quotedExponentPanCli.ExitCode == 1 &&
              quotedExponentPanCli.Out.Length == 0 &&
              quotedExponentPanCli.Err.Contains("SEV-1", StringComparison.Ordinal) &&
              !quotedExponentPanCli.Err.Contains("4111111111111111", StringComparison.Ordinal) &&
              !quotedExponentPanCli.Err.Contains("4.111111111111111", StringComparison.Ordinal),
            "M04Cli_QuotedExponentPanInput_ExitsOneWithSanitizedSev1Guidance");

        var quotedNumberCli = await InvokeCliAsync(quotedNumberSchemaFile);
        check(quotedNumberCli.ExitCode == 1 &&
              quotedNumberCli.Out.Length == 0 &&
              quotedNumberCli.Err.Contains("M04 reconciliation verification failed", StringComparison.Ordinal),
            "M04Cli_QuotedNumberNonPan_ExitsOneUnderStrictNumberHandling");

        var missingCli = await InvokeCliAsync(missingFile);
        check(missingCli.ExitCode == 1 &&
              missingCli.Err.Contains("M04 reconciliation verification failed", StringComparison.Ordinal) &&
              !missingCli.Err.Contains(missingFile, StringComparison.Ordinal),
            "M04Cli_MissingInputFile_ExitsOneWithSanitizedError");
    }
    finally
    {
        Directory.Delete(cliDir, recursive: true);
    }
}
