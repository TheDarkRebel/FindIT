using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FileOrder.Core;

public record FileEntry(string Path, long Size, DateTime Modified) : System.ComponentModel.INotifyPropertyChanged {
    // Selection keys must stay stable when the display tags change.
    public virtual bool Equals(FileEntry? other) => other != null && EqualityContract == other.EqualityContract
        && Path == other.Path && Size == other.Size && Modified == other.Modified;
    public override int GetHashCode() => HashCode.Combine(EqualityContract, Path, Size, Modified);
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    string tags = "";
    public string Name => System.IO.Path.GetFileName(Path);
    public string Type => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public string Category => Recommendations.Category(Type);
    [JsonIgnore] public string Tags {
        get => tags;
        set {
            if (tags == value) return;
            tags = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Tags)));
        }
    }
}
public class Settings {
    public List<string> Roots { get; set; } = [];
    public List<string> Exclusions { get; set; } = [];
    public bool TutorialCompleted { get; set; }
    public bool DarkTheme { get; set; }
    public int PaletteIndex { get; set; }
    public Dictionary<string, List<string>> FileTags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
public class PlanRow {
    public bool Included { get; set; } = true;
    public string Participation {
        get => Included ? "Включён" : "Пропущен";
        set => Included = value == "Включён";
    }
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
    public long Size { get; set; }
    public DateTime Modified { get; set; }
    public string Category { get; set; } = "";
    public string? SkipReason { get; set; }
    public string Status { get; set; } = "Готово";
}
public record JournalEntry(string Id, DateTime Time, string Source, string Target, string Hash, string State, string? UndoOf = null, string? Error = null);

public static class Recommendations {
    public static string Category(string ext) => ext switch {
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".svg" or ".ico" => "Изображения",
        ".psd" or ".ai" or ".fig" or ".sketch" or ".xd" or ".blend" => "Дизайн",
        ".pdf" or ".doc" or ".docx" or ".txt" or ".md" or ".rtf" or ".odt" => "Документы",
        ".xlsx" or ".xls" or ".csv" => "Таблицы",
        ".ppt" or ".pptx" => "Презентации",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Архивы",
        ".mp4" or ".mov" or ".avi" or ".mkv" => "Видео",
        ".mp3" or ".wav" or ".flac" or ".ogg" => "Музыка",
        _ => ""
    };
    public static List<PlanRow> Build(IEnumerable<FileEntry> files, string destination, bool safe = false) => files
        .Where(f => safe || f.Category != "")
        .Select(f => new PlanRow { Source = f.Path, Target = System.IO.Path.Combine(destination, safe ? "" : f.Category, f.Name), Category = safe ? "Безопасная зона" : f.Category, Size = f.Size, Modified = f.Modified })
        .Where(r => !r.Source.Equals(r.Target, StringComparison.OrdinalIgnoreCase)).ToList();

    public static List<PlanRow> BuildForDisplay(IEnumerable<FileEntry> files, string destination) {
        var rows = Build(files, destination);
        rows.AddRange(files.Where(f => f.Category == "").Select(f => new PlanRow {
            Included = false,
            Source = f.Path,
            Target = f.Path,
            Size = f.Size,
            Modified = f.Modified,
            Category = "Нет рекомендации",
            SkipReason = "Пропущено: для расширения нет правила категории",
            Status = "Пропущено: для расширения нет правила категории"
        }));
        return rows;
    }
}

public class Engine {
    private sealed record IndexContent(List<FileEntry> Files, IReadOnlyList<string> Folders, IReadOnlyDictionary<string, decimal> FolderSizes);
    private volatile IndexContent indexContent;

    public const string SafeZoneName = ".Файлопорядок-безопасная-зона";
    public string DataDirectory { get; }
    public Settings Settings { get; private set; }
    public List<FileEntry> Index => indexContent.Files;
    public IReadOnlyList<string> IndexedFolders => indexContent.Folders;
    public IReadOnlyDictionary<string, decimal> IndexedFolderSizes => indexContent.FolderSizes;
    public bool HasIndexSnapshot { get; private set; }
    public DateTime? IndexUpdatedAt { get; private set; }
    public List<string> ScanWarnings { get; } = [];
    private string JournalPath => System.IO.Path.Combine(DataDirectory, "journal.jsonl");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public Engine(string dataDirectory) {
        DataDirectory = NormalizePath(dataDirectory);
        Directory.CreateDirectory(DataDirectory);
        Settings = Read<Settings>("settings.json") ?? new();
        Settings.Roots = NormalizeDistinct(Settings.Roots);
        Settings.Exclusions = NormalizeExclusions(Settings.Exclusions);
        Settings.FileTags = NormalizeTagMap(Settings.FileTags);
        var indexPath = System.IO.Path.Combine(DataDirectory, "index.json");
        HasIndexSnapshot = File.Exists(indexPath);
        IndexUpdatedAt = HasIndexSnapshot ? File.GetLastWriteTime(indexPath) : null;
        indexContent = new(Read<List<FileEntry>>("index.json") ?? [], [], new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase));
    }
    private T? Read<T>(string file) {
        var path = System.IO.Path.Combine(DataDirectory, file);
        if (!File.Exists(path)) return default;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch (JsonException ex) { throw new IOException($"Файл {file} повреждён: {ex.Message} Исходный файл оставлен без изменений для восстановления.", ex); }
        catch (UnauthorizedAccessException ex) { throw new IOException($"Нет доступа к {file}: {ex.Message} Исходный файл оставлен без изменений.", ex); }
    }
    private void Save(string name, object value) {
        var path = System.IO.Path.Combine(DataDirectory, name);
        try {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, JsonOptions));
            File.Move(path + ".tmp", path, true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            throw new IOException($"Не удалось сохранить {name}: {ex.Message} Предыдущие данные оставлены активными.", ex);
        }
    }
    public void SaveSettings() {
        Settings.Roots = NormalizeDistinct(Settings.Roots);
        Settings.Exclusions = NormalizeExclusions(Settings.Exclusions);
        Settings.FileTags = NormalizeTagMap(Settings.FileTags);
        Save("settings.json", Settings);
    }
    private static Dictionary<string, List<string>> NormalizeTagMap(Dictionary<string, List<string>>? source) {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (source == null) return result;
        foreach (var pair in source) {
            if (string.IsNullOrWhiteSpace(pair.Key)) continue;
            try {
                var tags = (pair.Value ?? []).Where(t => !string.IsNullOrWhiteSpace(t))
                    .Select(t => t.Trim()).Where(t => t.Length <= 32 && !t.Any(char.IsControl))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(10).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (tags.Count > 0) result[NormalizePath(pair.Key)] = tags;
            } catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { }
        }
        return result;
    }
    private static List<string> NormalizeUserTags(IEnumerable<string> tags) {
        var result = tags.Select(t => t?.Trim() ?? "").Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (result.Count > 10) throw new IOException("Для одного файла можно указать не больше 10 тегов.");
        if (result.Any(t => t.Length > 32)) throw new IOException("Длина одного тега не должна превышать 32 символа.");
        if (result.Any(t => t.Any(char.IsControl) || t.IndexOfAny([',', ';']) >= 0)) throw new IOException("Тег не должен содержать запятые, точки с запятой или переносы строк.");
        return result.OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    public IReadOnlyList<string> GetTags(string path) {
        path = NormalizePath(path);
        return Settings.FileTags.TryGetValue(path, out var tags) ? tags.ToArray() : [];
    }
    public string GetTagText(string path) => string.Join(", ", GetTags(path));
    public void SetTags(string path, IEnumerable<string> tags) {
        path = NormalizePath(path);
        ValidatePath(path);
        if (!File.Exists(path)) throw new IOException("Файл не найден.");
        var normalized = NormalizeUserTags(tags);
        if (normalized.Count == 0) Settings.FileTags.Remove(path);
        else Settings.FileTags[path] = normalized;
        SaveSettings();
    }
    private void TransferTags(string source, string target, IReadOnlyList<string>? knownTags = null) {
        source = NormalizePath(source); target = NormalizePath(target);
        List<string> tags;
        if (knownTags != null) tags = knownTags.ToList();
        else if (Settings.FileTags.TryGetValue(source, out var existing)) tags = existing.ToList();
        else return;
        Settings.FileTags.Remove(source);
        if (tags.Count == 0) Settings.FileTags.Remove(target);
        else Settings.FileTags[target] = tags;
        SaveSettings();
    }
    public static string NormalizePath(string path) {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("Путь не задан.");
        var full = System.IO.Path.GetFullPath(path);
        var root = System.IO.Path.GetPathRoot(full);
        return root != null && full.Equals(root, StringComparison.OrdinalIgnoreCase)
            ? root
            : full.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
    }
    private static List<string> NormalizeDistinct(IEnumerable<string> paths) => paths
        .Where(p => !string.IsNullOrWhiteSpace(p))
        .Select(NormalizePath)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
    private static bool IsDriveRoot(string path) {
        var normalized = NormalizePath(path);
        var root = System.IO.Path.GetPathRoot(normalized);
        return root != null && normalized.Equals(NormalizePath(root), StringComparison.OrdinalIgnoreCase);
    }
    private static List<string> NormalizeExclusions(IEnumerable<string> paths) => NormalizeDistinct(paths)
        .Where(path => !IsDriveRoot(path))
        .ToList();
    public static bool Within(string path, string root) {
        path = NormalizePath(path);
        root = NormalizePath(root);
        var prefix = System.IO.Path.EndsInDirectorySeparator(root) ? root : root + System.IO.Path.DirectorySeparatorChar;
        return path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
    public static bool IsInSafeZone(string path) => NormalizePath(path)
        .Split([System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
        .Any(part => part.Equals(SafeZoneName, StringComparison.OrdinalIgnoreCase));
    public void ValidatePath(string path, bool requireScope = true) {
        path = System.IO.Path.GetFullPath(path);
        if (path.StartsWith(@"\\") || new DriveInfo(System.IO.Path.GetPathRoot(path)!).DriveType != DriveType.Fixed)
            throw new IOException("В MVP поддерживаются только локальные несъёмные диски.");
        var protectedRoots = new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), DataDirectory };
        if (protectedRoots.Any(p => p.Length > 0 && Within(path, p)) || Settings.Exclusions.Any(p => Within(path, p)))
            throw new IOException("Защищённая или исключённая папка: " + path);
        if (requireScope && !Settings.Roots.Any(p => Within(path, p))) throw new IOException("Путь вне выбранных рабочих папок.");
        for (var cursor = path; cursor != null; cursor = System.IO.Path.GetDirectoryName(cursor)) {
            if (new[] { ".git", ".codex", ".aws", "$Recycle.Bin", "System Volume Information" }.Contains(System.IO.Path.GetFileName(cursor), StringComparer.OrdinalIgnoreCase))
                throw new IOException("Служебная папка пропущена.");
            if ((File.Exists(cursor) || Directory.Exists(cursor)) && ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0 || (System.IO.Path.GetDirectoryName(cursor) != null && (File.GetAttributes(cursor) & FileAttributes.System) != 0)))
                throw new IOException("Системные пути и ссылки не обрабатываются.");
        }
    }
    public void AddRoot(string path) {
        path = NormalizePath(path);
        if (IsInSafeZone(path)) throw new IOException("Безопасную зону и её вложенные папки нельзя добавить как рабочую область.");
        ValidatePath(path, false);
        if (!Directory.Exists(path)) throw new IOException("Папка не найдена.");
        _ = Directory.EnumerateFileSystemEntries(path).Take(1).ToArray();
        if (!Settings.Roots.Contains(path, StringComparer.OrdinalIgnoreCase)) Settings.Roots.Add(path);
        SaveSettings();
    }
    public void AddExclusion(string path) {
        path = NormalizePath(path);
        if (IsDriveRoot(path)) throw new IOException("Нельзя исключить целый диск. Выберите конкретную папку внутри рабочей области.");
        if (!Directory.Exists(path)) throw new IOException("Папка не найдена.");
        if (!Settings.Roots.Any(root => Within(path, root)))
            throw new IOException("Папка исключения должна находиться внутри выбранной рабочей папки.");
        if (Settings.Roots.Any(root => NormalizePath(root).Equals(path, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Нельзя исключить рабочую папку целиком. Уберите её из списка рабочих папок.");
        ValidatePath(path, false);
        _ = Directory.EnumerateFileSystemEntries(path).Take(1).ToArray();
        if (!Settings.Exclusions.Contains(path, StringComparer.OrdinalIgnoreCase)) Settings.Exclusions.Add(path);
        SaveSettings();
    }
    public void Scan() {
        var files = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        var folders = new List<string>();
        ScanWarnings.Clear();
        var pending = new Stack<string>(Settings.Roots.Select(NormalizePath));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (pending.TryPop(out var folder)) {
            folder = NormalizePath(folder);
            if (!seen.Add(folder) || IsInSafeZone(folder)) continue;
            try {
                ValidatePath(folder);
                foreach (var path in Directory.EnumerateFiles(folder)) {
                    try { if (IsInSafeZone(path)) continue; ValidatePath(path); var f = new FileInfo(path); files[NormalizePath(path)] = new(NormalizePath(path), f.Length, f.LastWriteTimeUtc); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ScanWarnings.Add(path + ": " + ex.Message); }
                }
                foreach (var child in Directory.EnumerateDirectories(folder)) if (!IsInSafeZone(child)) pending.Push(child);
                folders.Add(folder);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ScanWarnings.Add(folder + ": " + ex.Message); }
        }
        var snapshot = files.Values.OrderBy(f => f.Name).ToList();
        folders.Sort(StringComparer.Ordinal);
        var folderSizes = BuildFolderSizes(snapshot, folders);
        var previousFolders = IndexedFolders;
        Save("index.json", snapshot);
        indexContent = new(snapshot, folders.SequenceEqual(previousFolders, StringComparer.Ordinal) ? previousFolders : folders, folderSizes);
        HasIndexSnapshot = true;
        IndexUpdatedAt = DateTime.Now;
    }
    private static IReadOnlyDictionary<string, decimal> BuildFolderSizes(IEnumerable<FileEntry> files, IReadOnlyList<string> folders) {
        var sizes = new Dictionary<string, decimal>(folders.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders) sizes.Add(folder, 0);
        foreach (var file in files) {
            var folder = System.IO.Path.GetDirectoryName(file.Path);
            if (folder != null) sizes[folder] = sizes.GetValueOrDefault(folder) + file.Size;
        }

        // A parent sorts before its descendants, so the reverse order accumulates children first.
        var paths = sizes.Keys.ToArray();
        Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
        for (int i = paths.Length - 1; i >= 0; i--) {
            var folder = paths[i];
            for (var parent = System.IO.Path.GetDirectoryName(folder); parent != null; parent = System.IO.Path.GetDirectoryName(parent)) {
                if (!sizes.TryGetValue(parent, out var total)) continue;
                sizes[parent] = total + sizes[folder];
                break;
            }
        }
        return sizes;
    }
    public IEnumerable<FileEntry> Search(string? query, string? type = "", DateTime? from = null, DateTime? to = null,
        string? tag = "", string? folder = null, bool includeSubfolders = true) {
        query ??= "";
        type = (type ?? "").Trim();
        tag = (tag ?? "").Trim();
        if (folder != null) folder = NormalizePath(folder);
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date) throw new IOException("Дата начала не может быть позже даты окончания.");
        var extension = type.Length == 0 || type.StartsWith('.') ? type : "." + type;
        return Index.Where(f =>
            Settings.Roots.Any(r => Within(f.Path, r))
            && !Settings.Exclusions.Any(r => Within(f.Path, r))
            && !IsInSafeZone(f.Path)
            && (folder == null || (includeSubfolders
                ? Within(f.Path, folder)
                : string.Equals(System.IO.Path.GetDirectoryName(f.Path), folder, StringComparison.OrdinalIgnoreCase)))
            && f.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            && (extension == "" || f.Type.Equals(extension, StringComparison.OrdinalIgnoreCase))
            && (!from.HasValue || f.Modified.ToLocalTime().Date >= from.Value.Date)
            && (!to.HasValue || f.Modified.ToLocalTime().Date <= to.Value.Date)
            && (tag == "" || GetTags(f.Path).Any(t => t.Contains(tag, StringComparison.OrdinalIgnoreCase))));
    }
    public List<PlanRow> BuildSortPlan(IReadOnlyList<FileEntry> files, string destination) {
        var rows = Recommendations.BuildForDisplay(files, destination);
        CheckPlan(rows);
        return rows;
    }
    public List<PlanRow> BuildSafeZonePlan(IEnumerable<FileEntry> files) {
        var rows = new List<PlanRow>();
        foreach (var file in files) {
            var root = Settings.Roots.Where(root => Within(file.Path, root)).MaxBy(root => root.Length)
                ?? throw new IOException("Путь вне выбранных рабочих папок: " + file.Path);
            var destination = Path.Combine(root, SafeZoneName);
            rows.AddRange(Recommendations.Build([file], destination, safe: true));
        }
        CheckPlan(rows);
        return rows;
    }
    public void CheckPlan(IEnumerable<PlanRow> rows) {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows) {
            try {
                if (!r.Included) { r.Status = r.SkipReason ?? "Исключено"; continue; }
                ValidatePath(r.Source); ValidatePath(r.Target);
                var f = new FileInfo(r.Source);
                if (!f.Exists || f.Length != r.Size || f.LastWriteTimeUtc != r.Modified) throw new IOException("Исходный файл изменён или отсутствует");
                if (File.Exists(r.Target) || Directory.Exists(r.Target) || !targets.Add(System.IO.Path.GetFullPath(r.Target))) throw new IOException("Конфликт имени — измените цель или исключите строку");
                if (!System.IO.Path.GetPathRoot(r.Source)!.Equals(System.IO.Path.GetPathRoot(r.Target), StringComparison.OrdinalIgnoreCase)) throw new IOException("В MVP перенос доступен только в пределах одного диска");
                r.Status = "Готово";
            } catch (Exception ex) { r.Status = ex.Message; }
        }
    }
    public static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    private void Append(JournalEntry entry) {
        using var stream = new FileStream(JournalPath, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry) + "\n"); stream.Write(bytes); stream.Flush(true);
    }
    public List<JournalEntry> Journal() {
        if (!File.Exists(JournalPath)) return [];
        var events = new List<JournalEntry>();
        foreach (var line in File.ReadLines(JournalPath)) {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { events.Add(JsonSerializer.Deserialize<JournalEntry>(line)!); }
            catch (JsonException) { throw new IOException("Журнал повреждён. Операции заблокированы; сохраните journal.jsonl для восстановления."); }
        }
        return events.GroupBy(e => e.Id).Select(g => g.Last()).OrderByDescending(e => e.Time).ToList();
    }
    public void Execute(IEnumerable<PlanRow> rows, bool confirmed) {
        if (!confirmed) throw new InvalidOperationException("План не подтверждён.");
        if (Journal().Any(e => e.State == "Намерение")) throw new IOException("Есть незавершённая операция. Сначала проверьте её в журнале.");
        foreach (var row in rows.Where(r => r.Included)) Move(row, null, null);
    }
    private void Move(PlanRow row, string? undoOf, string? expectedHash) {
        CheckPlan([row]); if (row.Status != "Готово") return;
        JournalEntry? intent = null;
        bool moved = false;
        try {
            var sourceTags = GetTags(row.Source).ToList();
            var hash = Hash(row.Source);
            if (expectedHash != null && hash != expectedHash) throw new IOException("Содержимое изменилось после перемещения; отмена запрещена.");
            CheckPlan([row]); if (row.Status != "Готово") return;
            intent = new(Guid.NewGuid().ToString(), DateTime.Now, row.Source, row.Target, hash, "Намерение", undoOf);
            Append(intent);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(row.Target)!);
            ValidatePath(row.Source); ValidatePath(row.Target);
            File.Move(row.Source, row.Target, false); moved = true;
            TransferTags(row.Source, row.Target, sourceTags);
            Append(intent with { State = "Выполнено" }); row.Status = "Выполнено";
        } catch (Exception ex) {
            row.Status = ex.Message;
            if (moved) throw new IOException("Файл перемещён, но запись результата не завершена. Проверьте журнал перед продолжением.", ex);
            if (intent != null) Append(intent with { State = "Ошибка", Error = ex.Message });
        }
    }
    public bool CanUndo(JournalEntry entry) => entry.State == "Выполнено" && entry.UndoOf == null && !Journal().Any(e => e.UndoOf == entry.Id && e.State == "Выполнено");
    public string Undo(JournalEntry entry, bool confirmed) {
        if (!confirmed || !CanUndo(entry)) throw new IOException("Отмена недоступна или не подтверждена.");
        if (Journal().Any(e => e.State == "Намерение")) throw new IOException("Сначала проверьте незавершённые операции.");
        var f = new FileInfo(entry.Target);
        if (!f.Exists) throw new IOException("Файл отсутствует в новом расположении.");
        try { ValidatePath(entry.Source); }
        catch (Exception ex) { return ex.Message; }
        if (File.Exists(entry.Source) || Directory.Exists(entry.Source))
            return "Нельзя отменить: исходный путь уже занят. Уберите или переименуйте существующий файл по исходному пути.";
        var row = new PlanRow { Source = entry.Target, Target = entry.Source, Size = f.Length, Modified = f.LastWriteTimeUtc };
        Move(row, entry.Id, entry.Hash); return row.Status;
    }
    public string Reconcile(JournalEntry entry) {
        if (entry.State != "Намерение") return "Запись завершена";
        ValidatePath(entry.Source); ValidatePath(entry.Target);
        bool source = File.Exists(entry.Source), target = File.Exists(entry.Target);
        if (!source && target && Hash(entry.Target) == entry.Hash) { TransferTags(entry.Source, entry.Target); Append(entry with { State = "Выполнено" }); return "Перемещение подтверждено по контрольной сумме"; }
        if (source && !target && Hash(entry.Source) == entry.Hash) { Append(entry with { State = "Ошибка", Error = "Операция не выполнена" }); return "Исходный файл на месте; повторного перемещения нет"; }
        return "Состояние неоднозначно. Требуется ручная проверка обоих путей; файлы не изменены.";
    }
}
