using FileOrder.Core;
using System.Diagnostics;
using System.Text.Json;

var root = Path.Combine(Directory.GetCurrentDirectory(), "test-artifacts", "FileOrder-tests-" + Guid.NewGuid());
Directory.CreateDirectory(root);
int assertions = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); assertions++; Console.WriteLine("PASS: " + label); }
void Reject(Action action, string label) { bool rejected = false; try { action(); } catch { rejected = true; } Check(rejected, label); }
string RejectMessage(Action action) { try { action(); return ""; } catch (Exception ex) { return ex.Message; } }
var data = Path.Combine(root, "data"); var area = Path.Combine(root, "work"); Directory.CreateDirectory(area);
var e = new Engine(data);
Check(!e.Settings.TutorialCompleted, "tutorial is incomplete by default");
e.Settings.TutorialCompleted = true; e.SaveSettings();
Check(new Engine(data).Settings.TutorialCompleted, "tutorial completion persists");
e.Settings.DarkTheme = true; e.Settings.PaletteIndex = 2; e.SaveSettings();
var themed = new Engine(data); Check(themed.Settings.DarkTheme && themed.Settings.PaletteIndex == 2, "theme and palette persist");
e.AddRoot(area);
Reject(() => e.AddExclusion(Path.GetPathRoot(area)!), "whole drive cannot be excluded");
Reject(() => e.AddExclusion(area), "whole working root cannot be excluded");
for (int i = 0; i < 20; i++) File.WriteAllText(Path.Combine(area, $"document-{i}.txt"), "Content " + i);
File.WriteAllText(Path.Combine(area, "unknown.xyz"), "untouched");
var excluded = Path.Combine(area, "excluded"); Directory.CreateDirectory(excluded); File.WriteAllText(Path.Combine(excluded, "secret.txt"), "secret"); e.AddExclusion(excluded);
e.Scan(); Check(e.Index.Count == 21, "index excludes configured folder");
Check(e.IndexUpdatedAt.HasValue && DateTime.Now - e.IndexUpdatedAt.Value < TimeSpan.FromMinutes(1), "index update time is recorded");
Check(e.Search("DOCUMENT-", " txt ").Count() == 20, "case insensitive name and trimmed type search");
Check(!e.Search("document", from: DateTime.Today.AddDays(1)).Any(), "date filter");
var taggedPath = Path.Combine(area, "document-0.txt"); e.SetTags(taggedPath, ["Учёба", "важное", "ВАЖНОЕ"]);
Check(e.GetTags(taggedPath).Count == 2 && e.GetTags(taggedPath).Contains("Учёба"), "file tags are normalized");
Check(new Engine(data).GetTags(taggedPath).Count == 2, "file tags persist across restart");
Check(e.Search("", tag: " уч ").Single().Path == taggedPath, "search by trimmed tag");
var unfiltered = e.Search(null, null, null, null, null).ToList();
Check(unfiltered.Count == 21 && unfiltered.Any(file => file.Path == taggedPath), "Search safely handles null string arguments");
var before = e.Index.ToDictionary(f => f.Path, f => Engine.Hash(f.Path));
var plan = Recommendations.Build(e.Index, Path.Combine(area, "sorted")); e.CheckPlan(plan);
Check(plan.Count == 20 && plan.All(r => r.Status == "Готово"), "known categories only");
Reject(() => e.Execute(plan, false), "explicit confirmation required");
Check(before.All(p => File.Exists(p.Key) && Engine.Hash(p.Key) == p.Value), "planning and rejecting preserve all 20 files");
e.Execute(plan, true); Check(plan.All(r => r.Status == "Выполнено"), "20 files moved");
var taggedTarget = plan.Single(r => r.Source == taggedPath).Target; Check(e.GetTags(taggedTarget).Count == 2 && e.GetTags(taggedPath).Count == 0, "tags follow moved file");
Check(e.Journal().Count == 20, "20 durable journal entries");
e = new Engine(data); Check(e.Settings.Roots.Count == 1, "settings persist across restart");
foreach (var entry in e.Journal()) Check(e.Undo(entry, true) == "Выполнено", "undo " + Path.GetFileName(entry.Source));
Check(before.All(p => File.Exists(p.Key) && Engine.Hash(p.Key) == p.Value), "all original paths and contents restored");
Check(e.GetTags(taggedPath).Count == 2, "tags return with undone file");
e.Scan();
var one = e.Index.First(f => f.Type == ".txt"); var target = Path.Combine(area, "collision.txt"); File.WriteAllText(target, "existing");
var collision = new PlanRow { Source = one.Path, Target = target, Size = one.Size, Modified = one.Modified };
e.Execute([collision], true); Check(File.ReadAllText(target) == "existing" && File.Exists(one.Path), "no overwriting on collision");
collision.Target = Path.Combine(area, "new.txt"); File.AppendAllText(one.Path, "changed"); e.Execute([collision], true); Check(!File.Exists(collision.Target), "stale plan rejected");
Reject(() => e.ValidatePath(Path.Combine(excluded, "secret.txt")), "excluded source rejected");
Reject(() => e.ValidatePath(Path.Combine(root, "outside.txt")), "out of scope destination rejected");
Reject(() => e.AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), "Windows directory rejected");
e.Scan(); var safe = Recommendations.Build(e.Index.Take(1), Path.Combine(area, ".Файлопорядок-безопасная-зона"), true); e.Execute(safe, true); Check(File.Exists(safe[0].Target), "safe zone move"); e.Scan(); Check(e.Index.All(f => !f.Path.Contains(".Файлопорядок-безопасная-зона")), "safe zone excluded from scan");
var safeEntry = e.Journal().First(j => j.Target == safe[0].Target);
File.WriteAllText(safeEntry.Source, "new occupant");
var undoResult = e.Undo(safeEntry, true);
Check(undoResult != "Выполнено" && File.ReadAllText(safeEntry.Source) == "new occupant", "undo never overwrites occupied original path");
Check(undoResult.Contains("исходный путь уже занят", StringComparison.OrdinalIgnoreCase), "Undo explains occupied original path clearly");
// Use a separate source for content-change protection.
var cpath = Path.Combine(area, "editable.txt"); File.WriteAllText(cpath, "old"); e.Scan(); var cplan = Recommendations.Build(e.Index.Where(f => f.Path == cpath), Path.Combine(area, "sorted")); e.Execute(cplan, true); var centry = e.Journal().First(j => j.Source == cpath); File.WriteAllText(centry.Target, "new"); Check(e.Undo(centry, true) != "Выполнено" && !File.Exists(cpath), "undo rejects altered contents");
// Simulate a crash after a move but before recording its result.
var crashSource = Path.Combine(area, "crash.txt"); File.WriteAllText(crashSource, "recover"); var crashTarget = Path.Combine(area, "recovered.txt"); var intent = new JournalEntry(Guid.NewGuid().ToString(), DateTime.Now, crashSource, crashTarget, Engine.Hash(crashSource), "Намерение"); File.AppendAllText(Path.Combine(data, "journal.jsonl"), JsonSerializer.Serialize(intent) + "\n"); File.Move(crashSource, crashTarget);
Reject(() => e.Execute([], true), "pending journal blocks new moves");
e.Reconcile(intent); Check(e.Journal().Single(j => j.Id == intent.Id).State == "Выполнено", "crash recovery reconciles by hash"); Check(e.Undo(e.Journal().Single(j => j.Id == intent.Id), true) == "Выполнено", "recovered operation can be undone");
// A 10,000-entry index isolates search performance from disk scanning.
var perfData = Path.Combine(root, "performance"); Directory.CreateDirectory(perfData);
File.WriteAllText(Path.Combine(perfData, "settings.json"), JsonSerializer.Serialize(new Settings { Roots = [area] }));
File.WriteAllText(Path.Combine(perfData, "index.json"), JsonSerializer.Serialize(Enumerable.Range(0,10000).Select(i => new FileEntry(Path.Combine(area,$"asset-{i}.png"),100,DateTime.UtcNow))));
var perf = new Engine(perfData); var times = new List<double>(); for(int i=0;i<20;i++){ var watch=Stopwatch.StartNew(); _=perf.Search("asset-"+i,"png").ToList(); times.Add(watch.Elapsed.TotalMilliseconds); }
Check(times.All(t => t < 3000), "20 searches over 10,000 metadata entries under 3 seconds"); Console.WriteLine($"Search maximum: {times.Max():F2} ms");

// A-01: canonical path identity is applied on load, add and compare; a nested root remains explicit.
var pathData = Path.Combine(root, "paths-data"); var pathArea = Path.Combine(root, "paths-work"); var nested = Path.Combine(pathArea, "nested"); Directory.CreateDirectory(nested);
var pathEngine = new Engine(pathData); pathEngine.AddRoot(pathArea); pathEngine.AddRoot(pathArea + Path.DirectorySeparatorChar); pathEngine.AddRoot(Path.Combine(pathArea, ".")); pathEngine.AddRoot(pathArea.ToUpperInvariant()); pathEngine.AddRoot(nested);
Check(pathEngine.Settings.Roots.Count == 2 && pathEngine.Settings.Roots.Contains(Engine.NormalizePath(nested), StringComparer.OrdinalIgnoreCase), "A-01 equivalent roots collapse and nested root remains");
var loadData = Path.Combine(root, "paths-load"); Directory.CreateDirectory(loadData); File.WriteAllText(Path.Combine(loadData, "settings.json"), JsonSerializer.Serialize(new Settings { Roots = [pathArea, pathArea + Path.DirectorySeparatorChar, Path.Combine(pathArea, ".")] }));
Check(new Engine(loadData).Settings.Roots.Count == 1, "A-01 saved settings normalized on load");
var legacyExclusionData = Path.Combine(root, "legacy-exclusion"); Directory.CreateDirectory(legacyExclusionData);
File.WriteAllText(Path.Combine(legacyExclusionData, "settings.json"), JsonSerializer.Serialize(new Settings { Roots = [pathArea], Exclusions = [Path.GetPathRoot(pathArea)!] }));
Check(new Engine(legacyExclusionData).Settings.Exclusions.Count == 0, "whole-drive exclusion from older settings is ignored");

// A-02: the exact safe-zone segment is excluded everywhere, including stale index data.
var zone = Path.Combine(pathArea, Engine.SafeZoneName); var zoneChild = Path.Combine(zone, "child"); Directory.CreateDirectory(zoneChild);
Reject(() => pathEngine.AddRoot(zone), "A-02 safe zone rejected as root");
Reject(() => pathEngine.AddRoot(zoneChild), "A-02 safe zone descendant rejected as root");
var similar = Path.Combine(pathArea, Engine.SafeZoneName + "-архив"); Directory.CreateDirectory(similar); File.WriteAllText(Path.Combine(similar, "visible.txt"), "visible");
pathEngine.AddRoot(similar); pathEngine.Scan(); Check(pathEngine.Index.Any(f => f.Path == Path.Combine(similar, "visible.txt")), "A-02 similarly named ordinary folder remains accessible");
var staleData = Path.Combine(root, "stale-zone-data"); Directory.CreateDirectory(staleData); File.WriteAllText(Path.Combine(staleData, "settings.json"), JsonSerializer.Serialize(new Settings { Roots = [pathArea] })); File.WriteAllText(Path.Combine(staleData, "index.json"), JsonSerializer.Serialize(new[] { new FileEntry(Path.Combine(zone, "hidden.txt"), 1, DateTime.UtcNow), new FileEntry(Path.Combine(similar, "visible.txt"), 7, DateTime.UtcNow) }));
Check(new Engine(staleData).Search("").Select(f => f.Name).SequenceEqual(["visible.txt"]), "A-02 stale safe-zone index entries excluded from search");

// A-03 / accepted policy R-3: persist the snapshot before making it active.
var updateData = Path.Combine(root, "update-data"); var updateArea = Path.Combine(root, "update-work"); Directory.CreateDirectory(updateArea); var updateEngine = new Engine(updateData); updateEngine.AddRoot(updateArea); File.WriteAllText(Path.Combine(updateArea, "old.txt"), "old"); updateEngine.Scan(); var oldIndexHash = Engine.Hash(Path.Combine(updateData, "index.json")); File.WriteAllText(Path.Combine(updateArea, "new.txt"), "new"); Directory.CreateDirectory(Path.Combine(updateData, "index.json.tmp"));
var saveError = RejectMessage(updateEngine.Scan); Check(saveError.Contains("index.json") && updateEngine.Index.Count == 1 && Engine.Hash(Path.Combine(updateData, "index.json")) == oldIndexHash && new Engine(updateData).Index.Count == 1, "A-03 failed save preserves active and durable index");
Directory.Delete(Path.Combine(updateData, "index.json.tmp")); updateEngine.Scan(); Check(updateEngine.Index.Count == 2 && new Engine(updateData).Index.Count == 2, "A-03 successful retry activates durable index");

var displayRows = Recommendations.BuildForDisplay([new FileEntry(Path.Combine(pathArea, "unknown.xyz"), 1, DateTime.UtcNow)], pathArea); Check(displayRows.Count == 1 && !displayRows[0].Included && displayRows[0].SkipReason != null, "DEF-01 unknown category is shown as an explicit skip");
var nestedFile = Path.Combine(nested, "example.txt"); File.WriteAllText(nestedFile, "source");
var unknownFile = Path.Combine(nested, "unknown.xyz"); File.WriteAllText(unknownFile, "unclassified");
var planDestination = Path.Combine(pathArea, "plan-destination");
var occupiedTarget = Path.Combine(planDestination, "Документы", "example.txt");
Directory.CreateDirectory(Path.GetDirectoryName(occupiedTarget)!); File.WriteAllText(occupiedTarget, "occupied");
pathEngine.Scan();
var nestedChild = Path.Combine(nested, "child"); Directory.CreateDirectory(nestedChild);
var nestedChildFile = Path.Combine(nestedChild, "example.txt"); File.WriteAllText(nestedChildFile, "descendant");
var otherFolder = Path.Combine(pathArea, "nested-extra"); Directory.CreateDirectory(otherFolder);
File.WriteAllText(Path.Combine(otherFolder, "example.txt"), "sibling");
var emptyFolder = Path.Combine(pathArea, "empty"); Directory.CreateDirectory(emptyFolder);
var excludedFolder = Path.Combine(pathArea, "excluded"); Directory.CreateDirectory(excludedFolder);
pathEngine.AddExclusion(excludedFolder);
File.WriteAllText(Path.Combine(excludedFolder, "excluded.txt"), "not indexed");
File.WriteAllText(Path.Combine(zoneChild, "hidden.txt"), "not indexed either");
pathEngine.Scan();
Check(pathEngine.IndexedFolders.Contains(emptyFolder) && !pathEngine.IndexedFolders.Contains(excludedFolder) && !pathEngine.IndexedFolders.Contains(zone),
    "folder tree includes empty directories and skips exclusions and the safe zone");
Check(pathEngine.Search("example", folder: nested).Select(file => file.Path).ToHashSet().SetEquals([nestedFile, nestedChildFile]),
    "folder search includes descendants without including similarly named siblings");
Check(pathEngine.Search("example", folder: nested, includeSubfolders: false).Single().Path == nestedFile,
    "direct folder search leaves out descendants and keeps the name filter");
var expectedNestedSize = new[] { nestedFile, unknownFile, nestedChildFile }.Sum(file => new FileInfo(file).Length);
Check(pathEngine.IndexedFolderSizes[nested] == expectedNestedSize && pathEngine.IndexedFolderSizes[emptyFolder] == 0,
    "folder sizes include nested files and distinguish empty folders");
Check(pathEngine.IndexedFolderSizes[pathArea] == pathEngine.Index.Sum(file => (decimal)file.Size)
    && !pathEngine.IndexedFolderSizes.ContainsKey(excludedFolder) && !pathEngine.IndexedFolderSizes.ContainsKey(zone),
    "folder size counts overlapping roots once and skips excluded paths");
var selectedFiles = pathEngine.Index.Where(f => f.Path == nestedFile || f.Path == unknownFile).ToList();
var sortPreview = pathEngine.BuildSortPlan(selectedFiles, planDestination);
var sortedFile = sortPreview.Single(row => row.Source == nestedFile);
var skippedFile = sortPreview.Single(row => row.Source == unknownFile);
Check(sortedFile.Target == occupiedTarget && sortedFile.Status.Contains("Конфликт") && !skippedFile.Included && skippedFile.Target == unknownFile && skippedFile.SkipReason != null,
    "engine sort plan reports the occupied target and the uncategorized file");
var safePreview = pathEngine.BuildSafeZonePlan(selectedFiles);
Check(safePreview.Count == 2 && safePreview.All(row => row.Included && row.Status == "Готово" && row.Target == Path.Combine(nested, Engine.SafeZoneName, Path.GetFileName(row.Source))),
    "engine safe-zone plan uses the innermost root for every selected file");
Check(File.ReadAllText(nestedFile) == "source" && File.ReadAllText(unknownFile) == "unclassified" && File.ReadAllText(occupiedTarget) == "occupied" && safePreview.All(row => !File.Exists(row.Target)) && pathEngine.Journal().Count == 0,
    "building and checking both plans leaves files and journal untouched");
Reject(() => pathEngine.Search("", from: DateTime.Today, to: DateTime.Today.AddDays(-1)).ToList(), "U1 invalid date range rejected");

// R-6: corrupt persisted data is never overwritten silently; the journal blocks integrity-dependent operations.
foreach (var file in new[] { "settings.json", "index.json" }) {
    var corruptData = Path.Combine(root, "corrupt-" + file.Replace('.', '-')); Directory.CreateDirectory(corruptData); var payload = "{broken"; File.WriteAllText(Path.Combine(corruptData, file), payload);
    var message = RejectMessage(() => _ = new Engine(corruptData)); Check(message.Contains(file) && File.ReadAllText(Path.Combine(corruptData, file)) == payload, $"R-6 corrupt {file} explained and preserved");
}
var journalData = Path.Combine(root, "corrupt-journal"); var journalArea = Path.Combine(root, "corrupt-journal-work"); Directory.CreateDirectory(journalArea); var journalEngine = new Engine(journalData); journalEngine.AddRoot(journalArea); var journalPayload = "{broken\n"; File.WriteAllText(Path.Combine(journalData, "journal.jsonl"), journalPayload);
var journalMessage = RejectMessage(() => journalEngine.Journal()); var executeMessage = RejectMessage(() => journalEngine.Execute([], true)); Check(journalMessage.Contains("повреждён", StringComparison.OrdinalIgnoreCase) && executeMessage.Contains("повреждён", StringComparison.OrdinalIgnoreCase) && File.ReadAllText(Path.Combine(journalData, "journal.jsonl")) == journalPayload, "R-6 corrupt journal preserved and operations blocked");

Console.WriteLine($"SUCCESS: {assertions} checks. Test files retained at {root}");
