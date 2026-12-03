using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NihongoWeb.Data.Entities;
using NihongoWeb.Models.Kanji;

namespace NihongoWeb.Services;

/// <summary>
/// Browser-backed implementation of IKanjiService storing all Kanji groups, items, readings, vocabularies, and progress in IndexedDB.
/// Auto-seeds the bundled 563-Kanji N4 dataset from static JSON on first visit.
/// <para>VN: Triển khai nghiệp vụ học Kanji chạy hoàn toàn trên trình duyệt (IndexedDB), tự động nạp bộ 563 chữ Kanji N4 từ JSON tĩnh.</para>
/// </summary>
public class KanjiService(
    BrowserDbStore dbStore,
    HttpClient httpClient,
    ILogger<KanjiService> logger) : IKanjiService
{
    #region Constants, State & JSON Options

    private const string StorageKey = "kanji_state_v1";
    private const string DefaultSeedUrl = "data-json/kanji_n4.json";

    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions StoreJsonOptions = new()
    {
        WriteIndented = false,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private KanjiDbState? _state;
    private bool _seedChecked;

    private sealed class KanjiDbState
    {
        public int NextGroupId { get; set; } = 1;
        public int NextKanjiId { get; set; } = 1;
        public int NextReadingId { get; set; } = 1;
        public int NextVocabId { get; set; } = 1;
        public List<KanjiGroup> Groups { get; set; } = new();
    }

    #endregion

    #region Persistence & Initialization

    private async Task<KanjiDbState> EnsureLoadedAsync()
    {
        if (_state is not null)
        {
            return _state;
        }

        await _gate.WaitAsync();
        try
        {
            if (_state is not null)
            {
                return _state;
            }

            string? raw = await dbStore.GetStringAsync(StorageKey);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    var loaded = JsonSerializer.Deserialize<KanjiDbState>(raw, ReadJsonOptions);
                    if (loaded is not null)
                    {
                        RewireNavigationProperties(loaded);
                        _state = loaded;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Could not deserialize stored Kanji state; reinitializing.");
                }
            }

            _state ??= new KanjiDbState();
        }
        finally
        {
            _gate.Release();
        }

        if (!_seedChecked)
        {
            _seedChecked = true;
            await SeedDefaultN4IfEmptyAsync();
        }

        return _state;
    }

    private async Task SaveStateAsync()
    {
        if (_state is null) return;
        string json = JsonSerializer.Serialize(_state, StoreJsonOptions);
        await dbStore.SetStringAsync(StorageKey, json);
    }

    private static void RewireNavigationProperties(KanjiDbState state)
    {
        int maxGroupId = 0;
        int maxKanjiId = 0;
        int maxReadingId = 0;
        int maxVocabId = 0;

        foreach (var group in state.Groups)
        {
            if (group.Id > maxGroupId) maxGroupId = group.Id;
            group.KanjiItems ??= new List<KanjiItem>();

            foreach (var item in group.KanjiItems)
            {
                if (item.Id > maxKanjiId) maxKanjiId = item.Id;
                item.KanjiGroupId = group.Id;
                item.KanjiGroup = group;
                item.Readings ??= new List<KanjiReading>();

                foreach (var reading in item.Readings)
                {
                    if (reading.Id > maxReadingId) maxReadingId = reading.Id;
                    reading.KanjiItemId = item.Id;
                    reading.KanjiItem = null;
                    reading.Vocabularies ??= new List<KanjiVocabulary>();

                    foreach (var vocab in reading.Vocabularies)
                    {
                        if (vocab.Id > maxVocabId) maxVocabId = vocab.Id;
                        vocab.KanjiReadingId = reading.Id;
                        vocab.KanjiReading = null;
                    }
                }
            }
        }

        state.NextGroupId = Math.Max(state.NextGroupId, maxGroupId + 1);
        state.NextKanjiId = Math.Max(state.NextKanjiId, maxKanjiId + 1);
        state.NextReadingId = Math.Max(state.NextReadingId, maxReadingId + 1);
        state.NextVocabId = Math.Max(state.NextVocabId, maxVocabId + 1);
    }

    public sealed class KanjiProgressEntry
    {
        public string GroupName { get; set; } = string.Empty;
        public string Character { get; set; } = string.Empty;
        public bool IsLearned { get; set; }
        public int WriteCount { get; set; }
        public DateTime? LearnedAt { get; set; }
    }

    /// <summary>
    /// Exports only lightweight learner progress entries (IsLearned / WriteCount) — typically &lt;10 KB.
    /// </summary>
    public async Task<List<KanjiProgressEntry>> ExportProgressOnlyAsync()
    {
        var state = await EnsureLoadedAsync();
        var list = new List<KanjiProgressEntry>();

        foreach (var g in state.Groups)
        {
            foreach (var k in g.KanjiItems)
            {
                if (k.IsLearned || k.WriteCount > 0)
                {
                    list.Add(new KanjiProgressEntry
                    {
                        GroupName = g.Name,
                        Character = k.Character,
                        IsLearned = k.IsLearned,
                        WriteCount = k.WriteCount,
                        LearnedAt = k.LearnedAt
                    });
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Applies lightweight progress entries onto the loaded Kanji groups (matched by GroupName + Character, fallback Character).
    /// </summary>
    public async Task<(bool Success, int AppliedCount, string? Error)> ImportProgressOnlyAsync(List<KanjiProgressEntry>? entries)
    {
        if (entries is null) return (false, 0, "Không có dữ liệu KanjiProgress.");

        try
        {
            var state = await EnsureLoadedAsync();
            var byGroupAndChar = new Dictionary<(string, string), KanjiItem>();
            var byChar = new Dictionary<string, KanjiItem>(StringComparer.Ordinal);

            foreach (var g in state.Groups)
            {
                foreach (var k in g.KanjiItems)
                {
                    byGroupAndChar[(g.Name.Trim().ToLowerInvariant(), k.Character)] = k;
                    byChar.TryAdd(k.Character, k);
                }
            }

            int applied = 0;
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Character)) continue;
                string gKey = (entry.GroupName ?? string.Empty).Trim().ToLowerInvariant();

                if (!byGroupAndChar.TryGetValue((gKey, entry.Character), out var target) &&
                    !byChar.TryGetValue(entry.Character, out target))
                {
                    continue;
                }

                target.IsLearned = entry.IsLearned;
                target.WriteCount = entry.WriteCount;
                target.LearnedAt = entry.LearnedAt;
                target.UpdatedAt = DateTime.UtcNow;
                applied++;
            }

            await SaveStateAsync();
            return (true, applied, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to apply compact Kanji progress.");
            return (false, 0, ex.Message);
        }
    }

    /// <summary>
    /// Exports the raw browser state JSON (including IsLearned and WriteCount progress) for full backup/sync.
    /// </summary>
    public async Task<string> ExportRawStateJsonAsync()
    {
        var state = await EnsureLoadedAsync();
        return JsonSerializer.Serialize(state, StoreJsonOptions);
    }

    /// <summary>
    /// Restores a previously exported raw browser state JSON (including all progress).
    /// </summary>
    public async Task<(bool Success, string? Error)> ImportRawStateJsonAsync(string rawStateJson)
    {
        if (string.IsNullOrWhiteSpace(rawStateJson)) return (false, "Dữ liệu KanjiState trống.");

        try
        {
            var loaded = JsonSerializer.Deserialize<KanjiDbState>(rawStateJson, ReadJsonOptions);
            if (loaded is null) return (false, "Không thể phân tích KanjiState.");
            RewireNavigationProperties(loaded);
            _state = loaded;
            _seedChecked = true;
            await SaveStateAsync();
            return (true, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to restore Kanji raw state.");
            return (false, ex.Message);
        }
    }

    /// <inheritdoc />
    public async Task SeedDefaultN4IfEmptyAsync()
    {
        var state = _state ?? await EnsureLoadedAsync();
        if (state.Groups.Count > 0)
        {
            return;
        }

        try
        {
            string rawJson = await httpClient.GetStringAsync(DefaultSeedUrl);
            var options = new KanjiImportOptions
            {
                TargetMode = KanjiImportTargetMode.NewGroup,
                NewGroupName = "Kanji N4",
                NewGroupDescription = "563 chữ Kanji N4 mở rộng kèm âm On/Kun, cách nhớ và từ vựng ghép",
                DuplicateStrategy = KanjiDuplicateStrategy.Skip
            };

            var result = await ExecuteJsonImportAsync(rawJson, options);
            if (result.Success)
            {
                logger.LogInformation("Seeded default Kanji N4 dataset in browser: {KanjiCount} Kanji, {VocabCount} vocabularies.",
                    result.KanjiAdded, result.VocabulariesImported);
            }
            else
            {
                logger.LogWarning("Failed to seed Kanji N4 dataset: {Errors}", string.Join("; ", result.Errors));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error while seeding default Kanji N4 data from {SeedUrl}.", DefaultSeedUrl);
        }
    }

    #endregion

    #region Group Operations

    /// <inheritdoc />
    public async Task<List<KanjiGroupStatsDto>> GetGroupsWithStatsAsync()
    {
        var state = await EnsureLoadedAsync();

        return state.Groups
            .OrderBy(g => g.DisplayOrder)
            .ThenBy(g => g.Id)
            .Select(g => new KanjiGroupStatsDto
            {
                Id = g.Id,
                Name = g.Name,
                Description = g.Description,
                DisplayOrder = g.DisplayOrder,
                CreatedAt = g.CreatedAt,
                TotalKanji = g.KanjiItems.Count,
                LearnedKanji = g.KanjiItems.Count(k => k.IsLearned),
                TotalWrites = g.KanjiItems.Sum(k => k.WriteCount),
                TotalVocabularies = g.KanjiItems.SelectMany(k => k.Readings).SelectMany(r => r.Vocabularies).Count()
            })
            .ToList();
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message, KanjiGroup? Group)> CreateGroupAsync(KanjiGroupFormModel model)
    {
        string trimmedName = model.Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return (false, "Tên nhóm Kanji không được để trống.", null);
        }

        var state = await EnsureLoadedAsync();

        if (state.Groups.Any(g => g.Name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, $"Nhóm \"{trimmedName}\" đã tồn tại.", null);
        }

        int nextOrder = state.Groups.Count > 0 ? state.Groups.Max(g => g.DisplayOrder) + 1 : 0;

        var group = new KanjiGroup
        {
            Id = state.NextGroupId++,
            Name = trimmedName,
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            DisplayOrder = nextOrder,
            CreatedAt = DateTime.UtcNow,
            KanjiItems = new List<KanjiItem>()
        };

        state.Groups.Add(group);
        await SaveStateAsync();

        return (true, $"Đã tạo nhóm \"{group.Name}\" thành công.", group);
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> UpdateGroupAsync(KanjiGroupFormModel model)
    {
        string trimmedName = model.Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return (false, "Tên nhóm Kanji không được để trống.");
        }

        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.Id == model.Id);
        if (group is null)
        {
            return (false, "Không tìm thấy nhóm Kanji cần sửa.");
        }

        if (state.Groups.Any(g => g.Id != model.Id && g.Name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, $"Tên nhóm \"{trimmedName}\" đã được sử dụng.");
        }

        group.Name = trimmedName;
        group.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
        group.UpdatedAt = DateTime.UtcNow;

        await SaveStateAsync();
        return (true, $"Đã cập nhật nhóm \"{group.Name}\".");
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> DeleteGroupAsync(int groupId)
    {
        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null)
        {
            return (false, "Không tìm thấy nhóm Kanji cần xóa.");
        }

        string name = group.Name;
        state.Groups.Remove(group);
        await SaveStateAsync();

        return (true, $"Đã xóa nhóm \"{name}\" cùng toàn bộ chữ Kanji bên trong.");
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> ResetGroupProgressAsync(int groupId)
    {
        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null || group.KanjiItems.Count == 0)
        {
            return (false, "Nhóm này chưa có chữ Kanji nào.");
        }

        foreach (var item in group.KanjiItems)
        {
            item.IsLearned = false;
            item.LearnedAt = null;
        }

        await SaveStateAsync();
        return (true, $"Đã đặt lại tiến độ học của {group.KanjiItems.Count} chữ Kanji về Chưa học.");
    }

    #endregion

    #region Kanji Query & Progress Operations

    /// <inheritdoc />
    public async Task<List<KanjiGridCellDto>> GetGridCellsAsync(int? groupId)
    {
        var state = await EnsureLoadedAsync();

        IEnumerable<KanjiItem> query = state.Groups.SelectMany(g => g.KanjiItems);
        if (groupId.HasValue && groupId.Value > 0)
        {
            query = query.Where(k => k.KanjiGroupId == groupId.Value);
        }

        return query
            .OrderBy(k => k.KanjiGroupId)
            .ThenBy(k => k.DisplayOrder)
            .ThenBy(k => k.Id)
            .Select(BuildGridCell)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<KanjiItem?> GetKanjiDetailAsync(int kanjiId)
    {
        var state = await EnsureLoadedAsync();
        var item = state.Groups.SelectMany(g => g.KanjiItems).FirstOrDefault(k => k.Id == kanjiId);
        return item is null ? null : CloneItemDetached(item);
    }

    /// <inheritdoc />
    public async Task<List<KanjiGridCellDto>> GetGroupKanjiSequenceAsync(int groupId)
    {
        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null) return new List<KanjiGridCellDto>();

        return group.KanjiItems
            .OrderBy(k => k.DisplayOrder)
            .ThenBy(k => k.Id)
            .Select(k => new KanjiGridCellDto
            {
                Id = k.Id,
                KanjiGroupId = k.KanjiGroupId,
                Character = k.Character,
                HanViet = k.HanViet,
                MeaningNote = k.MeaningNote,
                Mnemonic = k.Mnemonic,
                DisplayOrder = k.DisplayOrder,
                IsLearned = k.IsLearned,
                WriteCount = k.WriteCount
            })
            .ToList();
    }

    /// <inheritdoc />
    public async Task<List<KanjiItem>> GetKanjiItemsWithDetailsAsync(
        int? groupId,
        KanjiProgressFilter filter = KanjiProgressFilter.All,
        bool shuffle = false)
    {
        var state = await EnsureLoadedAsync();

        IEnumerable<KanjiItem> query = state.Groups.SelectMany(g => g.KanjiItems);
        if (groupId.HasValue && groupId.Value > 0)
        {
            query = query.Where(k => k.KanjiGroupId == groupId.Value);
        }

        query = filter switch
        {
            KanjiProgressFilter.UnlearnedOnly => query.Where(k => !k.IsLearned),
            KanjiProgressFilter.LearnedOnly => query.Where(k => k.IsLearned),
            _ => query
        };

        var items = query
            .OrderBy(k => k.KanjiGroupId)
            .ThenBy(k => k.DisplayOrder)
            .ThenBy(k => k.Id)
            .Select(CloneItemDetached)
            .ToList();

        if (shuffle && items.Count > 1)
        {
            ShuffleList(items);
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<bool> ToggleLearnedAsync(int kanjiId)
    {
        var state = await EnsureLoadedAsync();
        var item = state.Groups.SelectMany(g => g.KanjiItems).FirstOrDefault(k => k.Id == kanjiId);
        if (item is null) return false;

        item.IsLearned = !item.IsLearned;
        item.LearnedAt = item.IsLearned ? DateTime.UtcNow : null;
        item.UpdatedAt = DateTime.UtcNow;

        await SaveStateAsync();
        return item.IsLearned;
    }

    /// <inheritdoc />
    public async Task SetLearnedAsync(int kanjiId, bool isLearned)
    {
        var state = await EnsureLoadedAsync();
        var item = state.Groups.SelectMany(g => g.KanjiItems).FirstOrDefault(k => k.Id == kanjiId);
        if (item is null) return;

        item.IsLearned = isLearned;
        item.LearnedAt = isLearned ? DateTime.UtcNow : null;
        item.UpdatedAt = DateTime.UtcNow;

        await SaveStateAsync();
    }

    /// <inheritdoc />
    public async Task<(int WriteCount, bool IsLearned)> RecordWritePracticeAsync(int kanjiId, bool markLearned = false)
    {
        var state = await EnsureLoadedAsync();
        var item = state.Groups.SelectMany(g => g.KanjiItems).FirstOrDefault(k => k.Id == kanjiId);
        if (item is null) return (0, false);

        item.WriteCount += 1;
        if (markLearned && !item.IsLearned)
        {
            item.IsLearned = true;
            item.LearnedAt = DateTime.UtcNow;
        }
        item.UpdatedAt = DateTime.UtcNow;

        await SaveStateAsync();
        return (item.WriteCount, item.IsLearned);
    }

    #endregion

    #region Kanji CRUD Operations

    /// <inheritdoc />
    public async Task<(bool Success, string Message, int? CreatedId)> CreateKanjiAsync(KanjiFormModel model)
    {
        string character = model.Character.Trim();
        string hanViet = model.HanViet.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(character))
        {
            return (false, "Chữ Kanji không được để trống.", null);
        }

        if (string.IsNullOrWhiteSpace(hanViet))
        {
            return (false, "Âm Hán Việt không được để trống.", null);
        }

        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.Id == model.KanjiGroupId);
        if (group is null)
        {
            return (false, "Nhóm Kanji được chọn không tồn tại.", null);
        }

        if (group.KanjiItems.Any(k => k.Character == character))
        {
            return (false, $"Chữ Kanji \"{character}\" đã tồn tại trong nhóm này.", null);
        }

        int nextOrder = group.KanjiItems.Count > 0 ? group.KanjiItems.Max(k => k.DisplayOrder) + 1 : 0;
        int kanjiId = state.NextKanjiId++;

        var entity = new KanjiItem
        {
            Id = kanjiId,
            KanjiGroupId = group.Id,
            KanjiGroup = group,
            Character = character,
            HanViet = hanViet,
            MeaningNote = string.IsNullOrWhiteSpace(model.MeaningNote) ? null : model.MeaningNote.Trim(),
            Mnemonic = string.IsNullOrWhiteSpace(model.Mnemonic) ? null : model.Mnemonic.Trim(),
            DisplayOrder = nextOrder,
            IsLearned = model.IsLearned,
            LearnedAt = model.IsLearned ? DateTime.UtcNow : null,
            CreatedAt = DateTime.UtcNow,
            Readings = BuildReadingEntitiesFromForm(state, kanjiId, model.Readings)
        };

        group.KanjiItems.Add(entity);
        await SaveStateAsync();

        return (true, $"Đã thêm chữ Kanji \"{entity.Character}\" ({entity.HanViet}).", entity.Id);
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> UpdateKanjiAsync(KanjiFormModel model)
    {
        string character = model.Character.Trim();
        string hanViet = model.HanViet.Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(hanViet))
        {
            return (false, "Chữ Kanji và âm Hán Việt không được để trống.");
        }

        var state = await EnsureLoadedAsync();
        var oldGroup = state.Groups.FirstOrDefault(g => g.KanjiItems.Any(k => k.Id == model.Id));
        var existing = oldGroup?.KanjiItems.FirstOrDefault(k => k.Id == model.Id);

        if (existing is null || oldGroup is null)
        {
            return (false, "Không tìm thấy chữ Kanji cần cập nhật.");
        }

        var targetGroup = state.Groups.FirstOrDefault(g => g.Id == model.KanjiGroupId);
        if (targetGroup is null)
        {
            return (false, "Nhóm Kanji đích không tồn tại.");
        }

        if (targetGroup.KanjiItems.Any(k => k.Id != model.Id && k.Character == character))
        {
            return (false, $"Chữ Kanji \"{character}\" đã tồn tại trong nhóm đích.");
        }

        if (oldGroup.Id != targetGroup.Id)
        {
            oldGroup.KanjiItems.Remove(existing);
            targetGroup.KanjiItems.Add(existing);
        }

        existing.KanjiGroupId = targetGroup.Id;
        existing.KanjiGroup = targetGroup;
        existing.Character = character;
        existing.HanViet = hanViet;
        existing.MeaningNote = string.IsNullOrWhiteSpace(model.MeaningNote) ? null : model.MeaningNote.Trim();
        existing.Mnemonic = string.IsNullOrWhiteSpace(model.Mnemonic) ? null : model.Mnemonic.Trim();
        existing.IsLearned = model.IsLearned;
        existing.LearnedAt = model.IsLearned ? (existing.LearnedAt ?? DateTime.UtcNow) : null;
        existing.UpdatedAt = DateTime.UtcNow;
        existing.Readings = BuildReadingEntitiesFromForm(state, existing.Id, model.Readings);

        await SaveStateAsync();
        return (true, $"Đã cập nhật chữ Kanji \"{existing.Character}\" ({existing.HanViet}).");
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> DeleteKanjiAsync(int kanjiId)
    {
        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.KanjiItems.Any(k => k.Id == kanjiId));
        var item = group?.KanjiItems.FirstOrDefault(k => k.Id == kanjiId);

        if (item is null || group is null)
        {
            return (false, "Không tìm thấy chữ Kanji cần xóa.");
        }

        string label = $"{item.Character} ({item.HanViet})";
        group.KanjiItems.Remove(item);
        await SaveStateAsync();

        return (true, $"Đã xóa chữ Kanji {label}.");
    }

    #endregion

    #region Bulk JSON Import & Export

    /// <inheritdoc />
    public async Task<KanjiImportPreviewDto> PreviewJsonImportAsync(string rawJson, KanjiImportOptions options)
    {
        var preview = new KanjiImportPreviewDto();

        var parsed = ParseJsonPayload(rawJson, options);
        preview.DetectedFormat = parsed.DetectedFormat;
        preview.Errors.AddRange(parsed.Errors);
        preview.Warnings.AddRange(parsed.Warnings);

        if (parsed.Errors.Count > 0 || parsed.Bundles.Count == 0)
        {
            preview.IsValid = false;
            return preview;
        }

        var state = await EnsureLoadedAsync();
        var existingById = state.Groups.ToDictionary(g => g.Id);
        var existingByName = state.Groups.ToDictionary(g => g.Name.Trim().ToLowerInvariant());

        foreach (var bundle in parsed.Bundles)
        {
            KanjiGroup? matchedGroup = null;
            if (options.TargetMode == KanjiImportTargetMode.ExistingGroup &&
                options.ExistingGroupId.HasValue &&
                existingById.TryGetValue(options.ExistingGroupId.Value, out var byId))
            {
                matchedGroup = byId;
            }
            else if (existingByName.TryGetValue(bundle.Name.Trim().ToLowerInvariant(), out var byName))
            {
                matchedGroup = byName;
            }

            var existingChars = matchedGroup is not null
                ? matchedGroup.KanjiItems.Select(k => k.Character).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);

            int dupCount = 0;
            int newCount = 0;
            int vocabCount = 0;

            foreach (var item in bundle.Items)
            {
                if (existingChars.Contains(item.Kanji)) dupCount++;
                else newCount++;

                vocabCount += CountVocabInDto(item);
            }

            preview.Groups.Add(new KanjiGroupPreviewItemDto
            {
                GroupName = matchedGroup?.Name ?? bundle.Name,
                Description = bundle.Description,
                GroupAlreadyExists = matchedGroup is not null,
                TotalKanjiInPayload = bundle.Items.Count,
                NewKanjiCount = newCount,
                DuplicateKanjiCount = dupCount,
                TotalVocabCount = vocabCount,
                SampleCharacters = bundle.Items.Take(12).Select(i => i.Kanji).ToList()
            });

            preview.TotalKanji += bundle.Items.Count;
            preview.TotalNewKanji += newCount;
            preview.TotalDuplicateKanji += dupCount;
            preview.TotalVocabularies += vocabCount;
        }

        preview.TotalGroups = preview.Groups.Count;
        preview.IsValid = preview.Errors.Count == 0 && preview.TotalKanji > 0;
        return preview;
    }

    /// <inheritdoc />
    public async Task<KanjiImportResultDto> ExecuteJsonImportAsync(string rawJson, KanjiImportOptions options)
    {
        var result = new KanjiImportResultDto();

        var parsed = ParseJsonPayload(rawJson, options);
        if (parsed.Errors.Count > 0 || parsed.Bundles.Count == 0)
        {
            result.Success = false;
            result.Errors.AddRange(parsed.Errors);
            result.Message = parsed.Errors.FirstOrDefault() ?? "Không có dữ liệu Kanji hợp lệ để nhập.";
            return result;
        }

        var state = _state ?? await EnsureLoadedAsync();

        try
        {
            int nextGroupOrder = state.Groups.Count > 0 ? state.Groups.Max(g => g.DisplayOrder) + 1 : 0;

            foreach (var bundle in parsed.Bundles)
            {
                KanjiGroup? targetGroup = null;

                if (options.TargetMode == KanjiImportTargetMode.ExistingGroup && options.ExistingGroupId.HasValue)
                {
                    targetGroup = state.Groups.FirstOrDefault(g => g.Id == options.ExistingGroupId.Value);
                    if (targetGroup is null)
                    {
                        throw new InvalidOperationException("Nhóm Kanji đích đã chọn không tồn tại.");
                    }
                }
                else
                {
                    string normalizedName = bundle.Name.Trim().ToLowerInvariant();
                    targetGroup = state.Groups.FirstOrDefault(g => g.Name.Trim().ToLowerInvariant() == normalizedName);

                    if (targetGroup is null)
                    {
                        targetGroup = new KanjiGroup
                        {
                            Id = state.NextGroupId++,
                            Name = bundle.Name.Trim(),
                            Description = string.IsNullOrWhiteSpace(bundle.Description) ? null : bundle.Description.Trim(),
                            DisplayOrder = nextGroupOrder++,
                            CreatedAt = DateTime.UtcNow,
                            KanjiItems = new List<KanjiItem>()
                        };
                        state.Groups.Add(targetGroup);
                        result.GroupsCreated++;
                    }
                }

                result.PrimaryGroupId ??= targetGroup.Id;

                var existingMap = targetGroup.KanjiItems.ToDictionary(k => k.Character, StringComparer.Ordinal);
                int nextKanjiOrder = targetGroup.KanjiItems.Count > 0
                    ? targetGroup.KanjiItems.Max(k => k.DisplayOrder) + 1
                    : 0;

                foreach (var dto in bundle.Items)
                {
                    if (existingMap.TryGetValue(dto.Kanji, out var existingItem))
                    {
                        if (options.DuplicateStrategy == KanjiDuplicateStrategy.Skip)
                        {
                            result.KanjiSkipped++;
                            continue;
                        }

                        existingItem.HanViet = dto.HanViet.ToUpperInvariant();
                        if (!string.IsNullOrWhiteSpace(dto.MeaningNote))
                        {
                            existingItem.MeaningNote = dto.MeaningNote.Trim();
                        }
                        if (!string.IsNullOrWhiteSpace(dto.CachNho))
                        {
                            existingItem.Mnemonic = dto.CachNho.Trim();
                        }
                        existingItem.UpdatedAt = DateTime.UtcNow;

                        var updatedReadings = BuildReadingEntitiesFromJson(state, existingItem.Id, dto);
                        existingItem.Readings = updatedReadings;

                        result.KanjiUpdated++;
                        result.VocabulariesImported += updatedReadings.Sum(r => r.Vocabularies.Count);
                    }
                    else
                    {
                        int kanjiId = state.NextKanjiId++;
                        var newReadings = BuildReadingEntitiesFromJson(state, kanjiId, dto);
                        var newItem = new KanjiItem
                        {
                            Id = kanjiId,
                            KanjiGroupId = targetGroup.Id,
                            KanjiGroup = targetGroup,
                            Character = dto.Kanji,
                            HanViet = dto.HanViet.ToUpperInvariant(),
                            MeaningNote = string.IsNullOrWhiteSpace(dto.MeaningNote) ? null : dto.MeaningNote.Trim(),
                            Mnemonic = string.IsNullOrWhiteSpace(dto.CachNho) ? null : dto.CachNho.Trim(),
                            DisplayOrder = nextKanjiOrder++,
                            IsLearned = false,
                            WriteCount = 0,
                            CreatedAt = DateTime.UtcNow,
                            Readings = newReadings
                        };

                        targetGroup.KanjiItems.Add(newItem);
                        existingMap[dto.Kanji] = newItem;

                        result.KanjiAdded++;
                        result.VocabulariesImported += newReadings.Sum(r => r.Vocabularies.Count);
                    }
                }
            }

            await SaveStateAsync();

            result.Success = true;
            result.Message = $"Nhập thành công: +{result.KanjiAdded} chữ mới"
                + (result.KanjiUpdated > 0 ? $", cập nhật {result.KanjiUpdated} chữ" : "")
                + (result.KanjiSkipped > 0 ? $", bỏ qua {result.KanjiSkipped} chữ trùng" : "")
                + $" ({result.VocabulariesImported} từ vựng).";
            return result;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Bulk Kanji JSON import failed.");
            result.Success = false;
            result.Errors.Add($"Lỗi khi lưu dữ liệu: {ex.Message}");
            result.Message = $"Nhập dữ liệu thất bại: {ex.Message}";
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<(string FileName, string JsonContent)> ExportGroupToJsonAsync(int groupId)
    {
        var state = await EnsureLoadedAsync();
        var group = state.Groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null)
        {
            return ("kanji_export.json", "[]");
        }

        var dtos = group.KanjiItems
            .OrderBy(k => k.DisplayOrder)
            .ThenBy(k => k.Id)
            .Select(MapEntityToJsonDto)
            .ToList();

        string safeSlug = SanitizeFileName(group.Name);
        string fileName = $"{safeSlug}_{DateTime.Now:yyyyMMdd}.json";
        string json = JsonSerializer.Serialize(dtos, WriteJsonOptions);

        return (fileName, json);
    }

    /// <inheritdoc />
    public async Task<(string FileName, string JsonContent)> ExportAllGroupsToJsonAsync()
    {
        var state = await EnsureLoadedAsync();

        var root = new KanjiMultiGroupJsonDto
        {
            Groups = state.Groups
                .OrderBy(g => g.DisplayOrder)
                .ThenBy(g => g.Id)
                .Select(g => new KanjiJsonGroupBundleDto
                {
                    Name = g.Name,
                    Description = g.Description,
                    Items = g.KanjiItems
                        .OrderBy(k => k.DisplayOrder)
                        .ThenBy(k => k.Id)
                        .Select(MapEntityToJsonDto)
                        .ToList()
                })
                .ToList()
        };

        string fileName = $"kanji_all_groups_{DateTime.Now:yyyyMMdd}.json";
        string json = JsonSerializer.Serialize(root, WriteJsonOptions);
        return (fileName, json);
    }

    #endregion

    #region Study & Quiz Generation

    /// <inheritdoc />
    public async Task<List<KanjiQuizQuestionDto>> GenerateQuizAsync(
        int? groupId,
        KanjiProgressFilter filter,
        KanjiQuizType quizType,
        int maxQuestions = 15)
    {
        var selectedItems = await GetKanjiItemsWithDetailsAsync(groupId, filter, shuffle: true);
        if (selectedItems.Count == 0)
        {
            return new List<KanjiQuizQuestionDto>();
        }

        var poolItems = await GetKanjiItemsWithDetailsAsync(groupId, KanjiProgressFilter.All, shuffle: false);
        if (poolItems.Count < 4)
        {
            poolItems = await GetKanjiItemsWithDetailsAsync(null, KanjiProgressFilter.All, shuffle: false);
        }

        var allHanViets = poolItems
            .Select(k => k.HanViet)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var allVocabs = poolItems
            .SelectMany(k => k.Readings)
            .SelectMany(r => r.Vocabularies)
            .ToList();

        var allMeanings = allVocabs
            .Select(v => v.Meaning)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var allHiraganas = allVocabs
            .Select(v => v.Hiragana)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var questions = new List<KanjiQuizQuestionDto>();
        var rng = Random.Shared;

        foreach (var item in selectedItems)
        {
            if (questions.Count >= maxQuestions) break;

            var itemVocabs = item.Readings.SelectMany(r => r.Vocabularies).ToList();

            var effectiveType = quizType;
            if (quizType == KanjiQuizType.Mixed)
            {
                var candidates = new List<KanjiQuizType> { KanjiQuizType.KanjiToHanViet };
                if (itemVocabs.Count > 0)
                {
                    candidates.Add(KanjiQuizType.VocabToMeaning);
                    candidates.Add(KanjiQuizType.VocabToHiragana);
                }
                effectiveType = candidates[rng.Next(candidates.Count)];
            }
            else if (itemVocabs.Count == 0 && quizType != KanjiQuizType.KanjiToHanViet)
            {
                effectiveType = KanjiQuizType.KanjiToHanViet;
            }

            KanjiQuizQuestionDto? q = effectiveType switch
            {
                KanjiQuizType.KanjiToHanViet => BuildHanVietQuestion(item, allHanViets, rng),
                KanjiQuizType.VocabToMeaning => BuildVocabMeaningQuestion(item, itemVocabs[rng.Next(itemVocabs.Count)], allMeanings, rng),
                KanjiQuizType.VocabToHiragana => BuildVocabHiraganaQuestion(item, itemVocabs[rng.Next(itemVocabs.Count)], allHiraganas, rng),
                _ => null
            };

            if (q is not null && q.Options.Count >= 2)
            {
                questions.Add(q);
            }
        }

        return questions;
    }

    /// <inheritdoc />
    public async Task<List<KanjiLessonSummaryDto>> GetLessonsForGroupAsync(int groupId, int lessonSize = 5)
    {
        if (lessonSize <= 0) lessonSize = 5;

        var orderedCells = await GetGridCellsAsync(groupId);
        var lessons = new List<KanjiLessonSummaryDto>();

        for (int i = 0; i < orderedCells.Count; i += lessonSize)
        {
            var chunk = orderedCells.Skip(i).Take(lessonSize).ToList();
            lessons.Add(new KanjiLessonSummaryDto
            {
                LessonNumber = (i / lessonSize) + 1,
                StartIndex = i + 1,
                EndIndex = i + chunk.Count,
                Items = chunk
            });
        }

        return lessons;
    }

    /// <inheritdoc />
    public async Task<(List<KanjiItem> LessonItems, List<KanjiLessonStepDto> Steps)> BuildLessonSessionAsync(
        int groupId,
        int lessonNumber,
        KanjiLessonMode mode = KanjiLessonMode.Full,
        int lessonSize = 5)
    {
        if (lessonSize <= 0) lessonSize = 5;
        if (lessonNumber <= 0) lessonNumber = 1;

        var allGroupItems = await GetKanjiItemsWithDetailsAsync(groupId, KanjiProgressFilter.All, shuffle: false);
        int skip = (lessonNumber - 1) * lessonSize;
        var lessonItems = allGroupItems.Skip(skip).Take(lessonSize).ToList();

        if (lessonItems.Count == 0)
        {
            return (new List<KanjiItem>(), new List<KanjiLessonStepDto>());
        }

        var allUsages = allGroupItems.ToDictionary(k => k.Id, ResolveCanonicalUsage);
        var lessonUsages = lessonItems.Select(k => allUsages[k.Id]).ToList();

        var groupReadingPool = allUsages.Values
            .Select(u => u.Reading)
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var groupHanVietPool = allGroupItems
            .Select(k => k.HanViet)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var lessonHanViets = lessonItems
            .Select(k => k.HanViet)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var groupCompoundReadingPool = allGroupItems
            .SelectMany(k => k.Readings.Where(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(r => r.Vocabularies)
            .Where(v => v.Word.Length >= 2)
            .Select(v => CleanPrimaryKana(v.Hiragana))
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var groupVocabMeaningPool = allGroupItems
            .SelectMany(k => k.Readings)
            .SelectMany(r => r.Vocabularies)
            .Select(v => v.Meaning)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var lessonReadings = lessonUsages
            .Select(u => u.Reading)
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var steps = new List<KanjiLessonStepDto>();
        var rng = Random.Shared;

        if (mode == KanjiLessonMode.WritingOnly)
        {
            foreach (var item in lessonItems)
            {
                steps.Add(BuildWriteStep(item, allUsages[item.Id], isRecall: false));
            }

            var recallOrder = lessonItems.ToList();
            ShuffleList(recallOrder);
            foreach (var item in recallOrder)
            {
                steps.Add(BuildWriteStep(item, allUsages[item.Id], isRecall: true));
            }

            return (lessonItems, steps);
        }

        if (mode == KanjiLessonMode.QuizOnly)
        {
            int choices = Math.Min(4, Math.Max(2, lessonItems.Count));
            foreach (var item in lessonItems)
            {
                var usage = allUsages[item.Id];
                steps.Add(BuildLessonReadingQuizStep(item, usage, lessonReadings, groupReadingPool, choices, rng));
                steps.Add(BuildLessonHanVietQuizStep(item, usage, lessonHanViets, groupHanVietPool, choices, rng));
                var compoundStep = BuildLessonCompoundStep(item, usage, groupCompoundReadingPool, groupVocabMeaningPool, 4, rng);
                if (compoundStep is not null) steps.Add(compoundStep);
            }

            return (lessonItems, steps);
        }

        int firstBatchCount = Math.Min(2, lessonItems.Count);
        for (int i = 0; i < firstBatchCount; i++)
        {
            var item = lessonItems[i];
            steps.Add(BuildWriteStep(item, allUsages[item.Id], isRecall: false));
        }

        for (int i = 0; i < firstBatchCount; i++)
        {
            var item = lessonItems[i];
            var usage = allUsages[item.Id];
            steps.Add(BuildLessonReadingQuizStep(item, usage, lessonReadings, groupReadingPool, choiceCount: 2, rng));
            steps.Add(BuildLessonHanVietQuizStep(item, usage, lessonHanViets, groupHanVietPool, choiceCount: 2, rng));
        }

        for (int i = firstBatchCount; i < lessonItems.Count; i++)
        {
            var item = lessonItems[i];
            var usage = allUsages[item.Id];
            int choiceCount = Math.Min(4, i + 1);
            steps.Add(BuildWriteStep(item, usage, isRecall: false));
            steps.Add(BuildLessonReadingQuizStep(item, usage, lessonReadings, groupReadingPool, choiceCount, rng));
            steps.Add(BuildLessonHanVietQuizStep(item, usage, lessonHanViets, groupHanVietPool, choiceCount, rng));
        }

        foreach (var item in lessonItems)
        {
            var compoundStep = BuildLessonCompoundStep(
                item,
                allUsages[item.Id],
                groupCompoundReadingPool,
                groupVocabMeaningPool,
                choiceCount: Math.Min(4, Math.Max(2, lessonItems.Count)),
                rng);
            if (compoundStep is not null)
            {
                steps.Add(compoundStep);
            }
        }

        var recallItems = lessonItems.ToList();
        ShuffleList(recallItems);
        foreach (var item in recallItems)
        {
            steps.Add(BuildWriteStep(item, allUsages[item.Id], isRecall: true));
        }

        return (lessonItems, steps);
    }

    #endregion

    #region Private Helpers

    private static KanjiItem CloneItemDetached(KanjiItem source)
    {
        var clone = new KanjiItem
        {
            Id = source.Id,
            KanjiGroupId = source.KanjiGroupId,
            KanjiGroup = source.KanjiGroup is null
                ? null
                : new KanjiGroup
                {
                    Id = source.KanjiGroup.Id,
                    Name = source.KanjiGroup.Name,
                    Description = source.KanjiGroup.Description,
                    DisplayOrder = source.KanjiGroup.DisplayOrder,
                    CreatedAt = source.KanjiGroup.CreatedAt,
                    UpdatedAt = source.KanjiGroup.UpdatedAt
                },
            Character = source.Character,
            HanViet = source.HanViet,
            MeaningNote = source.MeaningNote,
            Mnemonic = source.Mnemonic,
            DisplayOrder = source.DisplayOrder,
            IsLearned = source.IsLearned,
            WriteCount = source.WriteCount,
            LearnedAt = source.LearnedAt,
            CreatedAt = source.CreatedAt,
            UpdatedAt = source.UpdatedAt,
            Readings = source.Readings
                .OrderBy(r => r.ReadingType == "On" ? 0 : 1)
                .ThenBy(r => r.DisplayOrder)
                .ThenBy(r => r.Id)
                .Select(r => new KanjiReading
                {
                    Id = r.Id,
                    KanjiItemId = r.KanjiItemId,
                    ReadingType = r.ReadingType,
                    Reading = r.Reading,
                    DisplayOrder = r.DisplayOrder,
                    Vocabularies = r.Vocabularies
                        .OrderBy(v => v.DisplayOrder)
                        .ThenBy(v => v.Id)
                        .Select(v => new KanjiVocabulary
                        {
                            Id = v.Id,
                            KanjiReadingId = v.KanjiReadingId,
                            Word = v.Word,
                            Hiragana = v.Hiragana,
                            Meaning = v.Meaning,
                            DisplayOrder = v.DisplayOrder
                        })
                        .ToList()
                })
                .ToList()
        };

        return clone;
    }

    private static KanjiGridCellDto BuildGridCell(KanjiItem item)
    {
        var sb = new StringBuilder();
        sb.Append(item.Character).Append(' ');
        sb.Append(item.HanViet.ToLowerInvariant()).Append(' ');
        sb.Append(RemoveVietnameseDiacritics(item.HanViet)).Append(' ');

        if (!string.IsNullOrWhiteSpace(item.MeaningNote))
        {
            sb.Append(item.MeaningNote.ToLowerInvariant()).Append(' ');
            sb.Append(RemoveVietnameseDiacritics(item.MeaningNote)).Append(' ');
        }

        int vocabCount = 0;
        foreach (var reading in item.Readings)
        {
            sb.Append(reading.Reading.ToLowerInvariant()).Append(' ');
            foreach (var vocab in reading.Vocabularies)
            {
                vocabCount++;
                sb.Append(vocab.Word).Append(' ');
                sb.Append(vocab.Hiragana).Append(' ');
                sb.Append(vocab.Meaning.ToLowerInvariant()).Append(' ');
                sb.Append(RemoveVietnameseDiacritics(vocab.Meaning)).Append(' ');
            }
        }

        return new KanjiGridCellDto
        {
            Id = item.Id,
            KanjiGroupId = item.KanjiGroupId,
            Character = item.Character,
            HanViet = item.HanViet,
            MeaningNote = item.MeaningNote,
            Mnemonic = item.Mnemonic,
            DisplayOrder = item.DisplayOrder,
            IsLearned = item.IsLearned,
            WriteCount = item.WriteCount,
            VocabCount = vocabCount,
            SearchIndex = sb.ToString()
        };
    }

    /// <summary>
    /// Strips Vietnamese diacritics for forgiving accent-insensitive client search (e.g., "trieu" matches "TRIỀU").
    /// </summary>
    public static string RemoveVietnameseDiacritics(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string normalized = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);

        foreach (char c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c switch
                {
                    'đ' => 'd',
                    'Đ' => 'd',
                    _ => char.ToLowerInvariant(c)
                });
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static List<KanjiReading> BuildReadingEntitiesFromForm(KanjiDbState state, int kanjiItemId, List<KanjiReadingFormModel> readings)
    {
        var result = new List<KanjiReading>();
        int order = 0;

        foreach (var r in readings)
        {
            string readingText = r.Reading.Trim();
            int readingId = state.NextReadingId++;

            var validVocabs = r.Vocabularies
                .Where(v => !string.IsNullOrWhiteSpace(v.Word) || !string.IsNullOrWhiteSpace(v.Meaning))
                .Select((v, idx) => new KanjiVocabulary
                {
                    Id = state.NextVocabId++,
                    KanjiReadingId = readingId,
                    Word = v.Word.Trim(),
                    Hiragana = v.Hiragana.Trim(),
                    Meaning = v.Meaning.Trim(),
                    DisplayOrder = idx
                })
                .ToList();

            if (string.IsNullOrWhiteSpace(readingText) && validVocabs.Count == 0)
            {
                continue;
            }

            result.Add(new KanjiReading
            {
                Id = readingId,
                KanjiItemId = kanjiItemId,
                ReadingType = r.ReadingType.Equals("Kun", StringComparison.OrdinalIgnoreCase) ? "Kun" : "On",
                Reading = string.IsNullOrWhiteSpace(readingText) ? "-" : readingText,
                DisplayOrder = order++,
                Vocabularies = validVocabs
            });
        }

        return result;
    }

    private static List<KanjiReading> BuildReadingEntitiesFromJson(KanjiDbState state, int kanjiItemId, KanjiJsonItemDto dto)
    {
        var result = new List<KanjiReading>();
        int order = 0;

        foreach (var on in dto.AmOn ?? [])
        {
            if (string.IsNullOrWhiteSpace(on.Am) && (on.TuVung is null || on.TuVung.Count == 0)) continue;
            int readingId = state.NextReadingId++;
            result.Add(new KanjiReading
            {
                Id = readingId,
                KanjiItemId = kanjiItemId,
                ReadingType = "On",
                Reading = string.IsNullOrWhiteSpace(on.Am) ? "-" : on.Am.Trim(),
                DisplayOrder = order++,
                Vocabularies = BuildVocabEntitiesFromJson(state, readingId, on.TuVung)
            });
        }

        foreach (var kun in dto.AmKun ?? [])
        {
            if (string.IsNullOrWhiteSpace(kun.Am) && (kun.TuVung is null || kun.TuVung.Count == 0)) continue;
            int readingId = state.NextReadingId++;
            result.Add(new KanjiReading
            {
                Id = readingId,
                KanjiItemId = kanjiItemId,
                ReadingType = "Kun",
                Reading = string.IsNullOrWhiteSpace(kun.Am) ? "-" : kun.Am.Trim(),
                DisplayOrder = order++,
                Vocabularies = BuildVocabEntitiesFromJson(state, readingId, kun.TuVung)
            });
        }

        return result;
    }

    private static List<KanjiVocabulary> BuildVocabEntitiesFromJson(KanjiDbState state, int readingId, List<KanjiJsonVocabDto>? vocabs)
    {
        if (vocabs is null || vocabs.Count == 0) return new List<KanjiVocabulary>();

        var list = new List<KanjiVocabulary>(vocabs.Count);
        int idx = 0;

        foreach (var v in vocabs)
        {
            string word = v.Kanji?.Trim() ?? string.Empty;
            string hiragana = v.Hiragana?.Trim() ?? string.Empty;
            string meaning = v.TiengViet?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(word) && string.IsNullOrWhiteSpace(meaning)) continue;

            list.Add(new KanjiVocabulary
            {
                Id = state.NextVocabId++,
                KanjiReadingId = readingId,
                Word = word,
                Hiragana = hiragana,
                Meaning = meaning,
                DisplayOrder = idx++
            });
        }

        return list;
    }

    private static KanjiJsonItemDto MapEntityToJsonDto(KanjiItem item)
    {
        var onReadings = item.Readings
            .Where(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.DisplayOrder)
            .Select(r => new KanjiJsonReadingDto
            {
                Am = r.Reading,
                TuVung = r.Vocabularies
                    .OrderBy(v => v.DisplayOrder)
                    .Select(v => new KanjiJsonVocabDto { Kanji = v.Word, Hiragana = v.Hiragana, TiengViet = v.Meaning })
                    .ToList()
            })
            .ToList();

        var kunReadings = item.Readings
            .Where(r => r.ReadingType.Equals("Kun", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => r.DisplayOrder)
            .Select(r => new KanjiJsonReadingDto
            {
                Am = r.Reading,
                TuVung = r.Vocabularies
                    .OrderBy(v => v.DisplayOrder)
                    .Select(v => new KanjiJsonVocabDto { Kanji = v.Word, Hiragana = v.Hiragana, TiengViet = v.Meaning })
                    .ToList()
            })
            .ToList();

        return new KanjiJsonItemDto
        {
            Kanji = item.Character,
            HanViet = item.HanViet,
            MeaningNote = item.MeaningNote,
            CachNho = item.Mnemonic,
            AmOn = onReadings,
            AmKun = kunReadings
        };
    }

    private static (string DetectedFormat, List<KanjiJsonGroupBundleDto> Bundles, List<string> Warnings, List<string> Errors)
        ParseJsonPayload(string rawJson, KanjiImportOptions options)
    {
        var bundles = new List<KanjiJsonGroupBundleDto>();
        var warnings = new List<string>();
        var errors = new List<string>();
        string detectedFormat = "Không xác định";

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            errors.Add("Nội dung JSON đang trống. Vui lòng dán JSON hoặc chọn file .json.");
            return (detectedFormat, bundles, warnings, errors);
        }

        string cleaned = rawJson.Trim().TrimStart('\uFEFF');

        try
        {
            using var doc = JsonDocument.Parse(cleaned, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                detectedFormat = "Mảng Kanji chuẩn (giống kanji_n4.json)";
                var items = JsonSerializer.Deserialize<List<KanjiJsonItemDto>>(cleaned, ReadJsonOptions) ?? new();

                string targetName = ResolveSingleBundleGroupName(options, fallbackName: null, errors);
                if (errors.Count == 0)
                {
                    bundles.Add(new KanjiJsonGroupBundleDto
                    {
                        Name = targetName,
                        Description = options.NewGroupDescription,
                        Items = SanitizeAndDedupeItems(items, targetName, warnings, errors)
                    });
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (TryGetPropertyCaseInsensitive(root, "groups", out var groupsProp) &&
                    groupsProp.ValueKind == JsonValueKind.Array)
                {
                    detectedFormat = "Gói nhiều nhóm Kanji ({ \"groups\": [...] })";
                    var multi = JsonSerializer.Deserialize<KanjiMultiGroupJsonDto>(cleaned, ReadJsonOptions);
                    if (multi?.Groups is null || multi.Groups.Count == 0)
                    {
                        errors.Add("Mảng \"groups\" không chứa nhóm Kanji nào.");
                    }
                    else
                    {
                        for (int i = 0; i < multi.Groups.Count; i++)
                        {
                            var g = multi.Groups[i];
                            string groupName = string.IsNullOrWhiteSpace(g.Name) ? $"Nhóm nhập #{i + 1}" : g.Name.Trim();
                            var sanitized = SanitizeAndDedupeItems(g.Items ?? new(), groupName, warnings, errors);
                            if (sanitized.Count > 0)
                            {
                                bundles.Add(new KanjiJsonGroupBundleDto
                                {
                                    Name = groupName,
                                    Description = g.Description,
                                    Items = sanitized
                                });
                            }
                            else
                            {
                                warnings.Add($"Nhóm \"{groupName}\" không có chữ Kanji hợp lệ nào nên sẽ được bỏ qua.");
                            }
                        }
                    }
                }
                else if (TryGetPropertyCaseInsensitive(root, "items", out var itemsProp) &&
                         itemsProp.ValueKind == JsonValueKind.Array)
                {
                    detectedFormat = "Gói 1 nhóm Kanji ({ \"name\", \"items\": [...] })";
                    string? jsonGroupName = null;
                    if (TryGetPropertyCaseInsensitive(root, "name", out var nProp) && nProp.ValueKind == JsonValueKind.String)
                        jsonGroupName = nProp.GetString();
                    else if (TryGetPropertyCaseInsensitive(root, "groupName", out var gnProp) && gnProp.ValueKind == JsonValueKind.String)
                        jsonGroupName = gnProp.GetString();

                    string? jsonDesc = null;
                    if (TryGetPropertyCaseInsensitive(root, "description", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                        jsonDesc = dProp.GetString();

                    var items = JsonSerializer.Deserialize<List<KanjiJsonItemDto>>(itemsProp.GetRawText(), ReadJsonOptions) ?? new();
                    string targetName = ResolveSingleBundleGroupName(options, jsonGroupName, errors);
                    if (errors.Count == 0)
                    {
                        bundles.Add(new KanjiJsonGroupBundleDto
                        {
                            Name = targetName,
                            Description = string.IsNullOrWhiteSpace(options.NewGroupDescription) ? jsonDesc : options.NewGroupDescription,
                            Items = SanitizeAndDedupeItems(items, targetName, warnings, errors)
                        });
                    }
                }
                else if (TryGetPropertyCaseInsensitive(root, "kanji", out _))
                {
                    detectedFormat = "1 đối tượng Kanji đơn lẻ";
                    var single = JsonSerializer.Deserialize<KanjiJsonItemDto>(cleaned, ReadJsonOptions);
                    string targetName = ResolveSingleBundleGroupName(options, fallbackName: null, errors);
                    if (errors.Count == 0 && single is not null)
                    {
                        bundles.Add(new KanjiJsonGroupBundleDto
                        {
                            Name = targetName,
                            Description = options.NewGroupDescription,
                            Items = SanitizeAndDedupeItems([single], targetName, warnings, errors)
                        });
                    }
                }
                else
                {
                    errors.Add("Cấu trúc JSON không khớp định dạng hỗ trợ. Hãy dùng mảng [{\"kanji\":...}] hoặc {\"groups\":[...]}.");
                }
            }
            else
            {
                errors.Add("JSON phải bắt đầu bằng dấu '[' (mảng Kanji) hoặc '{' (gói nhóm Kanji).");
            }
        }
        catch (JsonException jex)
        {
            errors.Add($"Lỗi cú pháp JSON tại dòng {jex.LineNumber + 1}: {jex.Message}");
        }

        if (errors.Count == 0 && bundles.Sum(b => b.Items.Count) == 0)
        {
            errors.Add("Không tìm thấy chữ Kanji hợp lệ nào trong JSON.");
        }

        return (detectedFormat, bundles, warnings, errors);
    }

    private static string ResolveSingleBundleGroupName(KanjiImportOptions options, string? fallbackName, List<string> errors)
    {
        if (options.TargetMode == KanjiImportTargetMode.ExistingGroup)
        {
            if (!options.ExistingGroupId.HasValue || options.ExistingGroupId.Value <= 0)
            {
                errors.Add("Vui lòng chọn một nhóm Kanji có sẵn để nhập dữ liệu vào.");
                return string.Empty;
            }
            return $"Group#{options.ExistingGroupId.Value}";
        }

        string chosen = !string.IsNullOrWhiteSpace(options.NewGroupName)
            ? options.NewGroupName.Trim()
            : (fallbackName?.Trim() ?? string.Empty);

        if (string.IsNullOrWhiteSpace(chosen))
        {
            errors.Add("Vui lòng nhập tên cho nhóm Kanji mới (hoặc dùng định dạng JSON có trường \"groups\"/\"name\").");
            return string.Empty;
        }

        return chosen;
    }

    private static List<KanjiJsonItemDto> SanitizeAndDedupeItems(
        List<KanjiJsonItemDto> rawItems,
        string groupName,
        List<string> warnings,
        List<string> errors)
    {
        var valid = new List<KanjiJsonItemDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < rawItems.Count; i++)
        {
            var item = rawItems[i];
            string ch = item.Kanji?.Trim() ?? string.Empty;
            string hv = item.HanViet?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(ch))
            {
                warnings.Add($"[{groupName}] Mục #{i + 1} bị thiếu trường \"kanji\" nên đã bỏ qua.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(hv))
            {
                hv = "?";
                warnings.Add($"[{groupName}] Chữ \"{ch}\" thiếu âm \"han_viet\", tạm gán \"?\".");
            }

            if (!seen.Add(ch))
            {
                warnings.Add($"[{groupName}] Chữ \"{ch}\" xuất hiện trùng lặp ngay trong file JSON, giữ bản xuất hiện đầu tiên.");
                continue;
            }

            item.Kanji = ch;
            item.HanViet = hv.ToUpperInvariant();
            valid.Add(item);
        }

        return valid;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement element, string propertyName, out JsonElement value)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static int CountVocabInDto(KanjiJsonItemDto dto)
    {
        int onVocabs = dto.AmOn?.Sum(r => r.TuVung?.Count ?? 0) ?? 0;
        int kunVocabs = dto.AmKun?.Sum(r => r.TuVung?.Count ?? 0) ?? 0;
        return onVocabs + kunVocabs;
    }

    private static string SanitizeFileName(string name)
    {
        string ascii = RemoveVietnameseDiacritics(name);
        var sb = new StringBuilder(ascii.Length);
        foreach (char c in ascii)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (c == ' ' || c == '-' || c == '_') sb.Append('_');
        }
        string cleaned = sb.ToString().Trim('_');
        return string.IsNullOrWhiteSpace(cleaned) ? "kanji_group" : cleaned;
    }

    private static KanjiQuizQuestionDto BuildHanVietQuestion(KanjiItem item, List<string> allHanViets, Random rng)
    {
        var distractors = allHanViets
            .Where(h => !h.Equals(item.HanViet, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => rng.Next())
            .Take(3)
            .ToList();

        var options = new List<string>(distractors) { item.HanViet };
        ShuffleList(options);

        string readingsSummary = BuildReadingsSummary(item);

        return new KanjiQuizQuestionDto
        {
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            PromptBadge = "Hán Việt",
            PromptMain = item.Character,
            PromptSub = "Chọn âm Hán Việt đúng cho chữ Kanji này",
            SpeakText = item.Readings.SelectMany(r => r.Vocabularies).FirstOrDefault()?.Word ?? item.Character,
            CorrectAnswer = item.HanViet,
            Options = options,
            Explanation = $"{item.Character} = {item.HanViet}" + (string.IsNullOrEmpty(readingsSummary) ? "" : $" • {readingsSummary}")
        };
    }

    private static KanjiQuizQuestionDto BuildVocabMeaningQuestion(
        KanjiItem item,
        KanjiVocabulary vocab,
        List<string> allMeanings,
        Random rng)
    {
        var distractors = allMeanings
            .Where(m => !m.Equals(vocab.Meaning, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => rng.Next())
            .Take(3)
            .ToList();

        var options = new List<string>(distractors) { vocab.Meaning };
        ShuffleList(options);

        return new KanjiQuizQuestionDto
        {
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            PromptBadge = "Nghĩa từ vựng",
            PromptMain = vocab.Word,
            PromptSub = vocab.Hiragana,
            SpeakText = vocab.Word,
            CorrectAnswer = vocab.Meaning,
            Options = options,
            Explanation = $"{vocab.Word} ({vocab.Hiragana}) = {vocab.Meaning} • Chữ {item.Character} ({item.HanViet})"
        };
    }

    private static KanjiQuizQuestionDto BuildVocabHiraganaQuestion(
        KanjiItem item,
        KanjiVocabulary vocab,
        List<string> allHiraganas,
        Random rng)
    {
        var distractors = allHiraganas
            .Where(h => !h.Equals(vocab.Hiragana, StringComparison.Ordinal))
            .OrderBy(_ => rng.Next())
            .Take(3)
            .ToList();

        var options = new List<string>(distractors) { vocab.Hiragana };
        ShuffleList(options);

        return new KanjiQuizQuestionDto
        {
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            PromptBadge = "Cách đọc Hiragana",
            PromptMain = vocab.Word,
            PromptSub = vocab.Meaning,
            SpeakText = vocab.Word,
            CorrectAnswer = vocab.Hiragana,
            Options = options,
            Explanation = $"{vocab.Word} đọc là {vocab.Hiragana} ({vocab.Meaning})"
        };
    }

    private static string BuildReadingsSummary(KanjiItem item)
    {
        var parts = new List<string>();
        var ons = item.Readings.Where(r => r.ReadingType == "On").Select(r => r.Reading).ToList();
        var kuns = item.Readings.Where(r => r.ReadingType == "Kun").Select(r => r.Reading).ToList();
        if (ons.Count > 0) parts.Add($"On: {string.Join(", ", ons)}");
        if (kuns.Count > 0) parts.Add($"Kun: {string.Join(", ", kuns)}");
        return string.Join(" | ", parts);
    }

    private static void ShuffleList<T>(IList<T> list)
    {
        var rng = Random.Shared;
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private sealed record CanonicalKanjiUsage(
        string SurfaceForm,
        string Reading,
        string StandaloneReading,
        string StandaloneRuleBadge,
        string StandaloneRuleKind,
        string MeaningOption,
        string MeaningPlain,
        string RuleBadge,
        string RuleKind,
        string SpeakText,
        string ExplanationNote);

    private static CanonicalKanjiUsage ResolveCanonicalUsage(KanjiItem item)
    {
        var kunReadings = item.Readings.Where(r => r.ReadingType.Equals("Kun", StringComparison.OrdinalIgnoreCase)).ToList();
        var onReadings = item.Readings.Where(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase)).ToList();

        var kunVocabs = kunReadings.SelectMany(r => r.Vocabularies).ToList();
        var onVocabs = onReadings.SelectMany(r => r.Vocabularies).ToList();

        string rawKunStandalone = CleanPrimaryKana(kunReadings.FirstOrDefault()?.Reading);
        string rawOnStandalone = CleanPrimaryKana(onReadings.FirstOrDefault()?.Reading);
        bool hasKunStandalone = !string.IsNullOrWhiteSpace(rawKunStandalone);
        string standaloneReading = hasKunStandalone ? rawKunStandalone : rawOnStandalone;
        string standaloneRuleKind = hasKunStandalone ? "Kun" : "On";
        string standaloneRuleBadge = hasKunStandalone ? "Âm Kun • Đứng 1 mình" : "Âm On • Âm đọc gốc Hán";

        var standaloneKun = kunVocabs.FirstOrDefault(v => string.Equals(v.Word, item.Character, StringComparison.Ordinal));
        if (standaloneKun is not null)
        {
            string reading = CleanPrimaryKana(standaloneKun.Hiragana);
            string meaning = standaloneKun.Meaning.Trim();
            string onSummary = BuildOnCompoundSummary(onReadings);
            return new CanonicalKanjiUsage(
                standaloneKun.Word, reading, reading, "Âm Kun • Đứng 1 mình", "Kun",
                $"{meaning} ({item.HanViet})", meaning, "Âm Kun • Đứng 1 mình", "Kun", reading,
                $"{item.Character} ({item.HanViet}) đứng 1 mình đọc theo Âm Kun là {reading} ({meaning})." + onSummary);
        }

        var standaloneOn = onVocabs.FirstOrDefault(v => string.Equals(v.Word, item.Character, StringComparison.Ordinal));
        if (standaloneOn is not null)
        {
            string reading = CleanPrimaryKana(standaloneOn.Hiragana);
            string meaning = standaloneOn.Meaning.Trim();
            return new CanonicalKanjiUsage(
                standaloneOn.Word, reading, reading, "Âm On • Đứng 1 mình", "On",
                $"{meaning} ({item.HanViet})", meaning, "Âm On • Đứng 1 mình", "On", reading,
                $"{item.Character} ({item.HanViet}) đứng độc lập đọc theo Âm On là {reading} ({meaning}).");
        }

        var okuriganaKun = kunVocabs.FirstOrDefault(v => IsOkuriganaKunWord(v.Word, item.Character));
        if (okuriganaKun is not null)
        {
            string reading = CleanPrimaryKana(okuriganaKun.Hiragana);
            string meaning = okuriganaKun.Meaning.Trim();
            string onSummary = BuildOnCompoundSummary(onReadings);
            return new CanonicalKanjiUsage(
                okuriganaKun.Word, reading, reading, "Âm Kun • Kèm Hiragana", "Kun",
                $"{meaning} ({item.HanViet})", meaning, "Âm Kun • Kèm Hiragana", "Kun", reading,
                $"{okuriganaKun.Word} có đuôi Hiragana (Okurigana) nên đọc theo Âm Kun là {reading} ({meaning})." + onSummary);
        }

        var compoundOn = onVocabs.FirstOrDefault(v => !v.Hiragana.Contains('/')) ?? onVocabs.FirstOrDefault();
        if (compoundOn is not null)
        {
            string reading = CleanPrimaryKana(compoundOn.Hiragana);
            string meaning = compoundOn.Meaning.Trim();
            string onKana = CleanPrimaryKana(onReadings.FirstOrDefault()?.Reading ?? "");
            return new CanonicalKanjiUsage(
                compoundOn.Word, reading, standaloneReading, standaloneRuleBadge, standaloneRuleKind,
                $"{meaning} ({item.HanViet})", meaning, "Âm On • Từ ghép Hán tự", "On", reading,
                $"{compoundOn.Word} là từ ghép Hán tự nên {item.Character} ({item.HanViet}) đọc theo Âm On ({onKana}) → {reading} ({meaning}).");
        }

        var compoundKun = kunVocabs.FirstOrDefault();
        if (compoundKun is not null)
        {
            string reading = CleanPrimaryKana(compoundKun.Hiragana);
            string meaning = compoundKun.Meaning.Trim();
            return new CanonicalKanjiUsage(
                compoundKun.Word, reading, standaloneReading, standaloneRuleBadge, standaloneRuleKind,
                $"{meaning} ({item.HanViet})", meaning, "Âm Kun • Từ ghép thuần Nhật", "Kun", reading,
                $"{compoundKun.Word} đọc theo Âm Kun là {reading} ({meaning}).");
        }

        string chosenReading = !string.IsNullOrWhiteSpace(standaloneReading) ? standaloneReading : item.HanViet;
        string plainMeaning = !string.IsNullOrWhiteSpace(item.MeaningNote) ? item.MeaningNote.Trim() : item.HanViet;

        return new CanonicalKanjiUsage(
            item.Character, chosenReading, chosenReading, standaloneRuleBadge, standaloneRuleKind,
            string.IsNullOrWhiteSpace(item.MeaningNote) ? item.HanViet : $"{item.MeaningNote.Trim()} ({item.HanViet})",
            plainMeaning, standaloneRuleBadge, standaloneRuleKind, chosenReading,
            $"{item.Character} ({item.HanViet}) có cách đọc {(hasKunStandalone ? "Âm Kun" : "Âm On")}: {chosenReading}.");
    }

    private static bool IsOkuriganaKunWord(string word, string kanjiChar)
    {
        if (string.IsNullOrWhiteSpace(word) || !word.StartsWith(kanjiChar, StringComparison.Ordinal) || word.Length <= kanjiChar.Length)
            return false;

        string tail = word[kanjiChar.Length..];
        bool hasHiragana = false;
        foreach (char c in tail)
        {
            if (c >= '\u4E00' && c <= '\u9FFF') return false;
            if (c >= '\u3040' && c <= '\u309F') hasHiragana = true;
        }
        return hasHiragana;
    }

    private static string CleanPrimaryKana(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string primary = raw.Split('/')[0].Trim();
        return primary.Replace(".", string.Empty).Replace("-", string.Empty).Trim();
    }

    private static string BuildOnCompoundSummary(List<KanjiReading> onReadings)
    {
        var onReading = onReadings.FirstOrDefault();
        if (onReading is null) return string.Empty;

        string onKana = CleanPrimaryKana(onReading.Reading);
        var compound = onReading.Vocabularies.FirstOrDefault(v => v.Word.Length >= 2 && !v.Hiragana.Contains('/'))
                       ?? onReading.Vocabularies.FirstOrDefault();

        return compound is not null
            ? $" Khi ghép từ như {compound.Word} → đọc Âm On ({onKana}): {CleanPrimaryKana(compound.Hiragana)} ({compound.Meaning})."
            : (!string.IsNullOrWhiteSpace(onKana) ? $" Khi ghép nhiều chữ Hán → đọc Âm On: {onKana}." : string.Empty);
    }

    private static string BuildWriteReadingsHint(KanjiItem item, CanonicalKanjiUsage usage)
    {
        var onKana = CleanPrimaryKana(item.Readings.FirstOrDefault(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase))?.Reading);
        var parts = new List<string>();

        if (usage.RuleKind == "Kun")
        {
            parts.Add($"Kun: {usage.SurfaceForm} ({usage.Reading})");
            if (!string.IsNullOrWhiteSpace(onKana)) parts.Add($"On: {onKana}");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(onKana)) parts.Add($"On: {onKana}");
            if (usage.SurfaceForm != item.Character) parts.Add($"{usage.SurfaceForm} ({usage.Reading})");
        }

        return string.Join("  •  ", parts);
    }

    private static KanjiLessonStepDto BuildWriteStep(KanjiItem item, CanonicalKanjiUsage usage, bool isRecall)
    {
        string spoken = !string.IsNullOrWhiteSpace(usage.StandaloneReading) ? usage.StandaloneReading : usage.Reading;

        return new KanjiLessonStepDto
        {
            StepType = isRecall ? KanjiLessonStepType.WriteRecall : KanjiLessonStepType.WriteGuided,
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            Instruction = isRecall ? "Viết lại từ trí nhớ..." : "Viết từ này...",
            PromptPrimary = item.HanViet,
            PromptSecondary = spoken,
            PromptTertiary = BuildWriteReadingsHint(item, usage),
            SpeakText = spoken,
            ReadingRuleBadge = usage.StandaloneRuleBadge,
            ReadingRuleKind = usage.StandaloneRuleKind,
            ExplanationNote = usage.ExplanationNote,
            Mnemonic = item.Mnemonic
        };
    }

    private static KanjiLessonStepDto BuildLessonReadingQuizStep(
        KanjiItem item,
        CanonicalKanjiUsage usage,
        List<string> lessonReadings,
        List<string> groupReadingPool,
        int choiceCount,
        Random rng)
    {
        var options = BuildOptionList(usage.Reading, lessonReadings, groupReadingPool, choiceCount, StringComparer.Ordinal, rng);

        return new KanjiLessonStepDto
        {
            StepType = KanjiLessonStepType.QuizReading,
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            Instruction = "Cách đọc đúng là...",
            PromptPrimary = usage.SurfaceForm,
            PromptSecondary = null,
            SpeakText = usage.Reading,
            CorrectAnswer = usage.Reading,
            Options = options,
            ReadingRuleBadge = usage.RuleBadge,
            ReadingRuleKind = usage.RuleKind,
            ExplanationNote = usage.ExplanationNote,
            Mnemonic = item.Mnemonic
        };
    }

    private static KanjiLessonStepDto BuildLessonHanVietQuizStep(
        KanjiItem item,
        CanonicalKanjiUsage usage,
        List<string> lessonHanViets,
        List<string> groupHanVietPool,
        int choiceCount,
        Random rng)
    {
        var options = BuildOptionList(item.HanViet, lessonHanViets, groupHanVietPool, choiceCount, StringComparer.OrdinalIgnoreCase, rng);
        string standaloneKana = !string.IsNullOrWhiteSpace(usage.StandaloneReading) ? usage.StandaloneReading : usage.Reading;

        return new KanjiLessonStepDto
        {
            StepType = KanjiLessonStepType.QuizMeaning,
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            Instruction = "Âm Hán Việt của chữ này...",
            PromptPrimary = item.Character,
            PromptSecondary = standaloneKana,
            SpeakText = standaloneKana,
            CorrectAnswer = item.HanViet,
            Options = options,
            ReadingRuleBadge = usage.StandaloneRuleBadge,
            ReadingRuleKind = usage.StandaloneRuleKind,
            ExplanationNote = $"{item.Character} có âm Hán Việt là {item.HanViet}, đọc khi đứng 1 mình là {standaloneKana}.",
            Mnemonic = item.Mnemonic
        };
    }

    private static KanjiLessonStepDto? BuildLessonCompoundStep(
        KanjiItem item,
        CanonicalKanjiUsage primaryUsage,
        List<string> groupCompoundReadingPool,
        List<string> groupVocabMeaningPool,
        int choiceCount,
        Random rng)
    {
        var onReadings = item.Readings.Where(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase)).ToList();

        var onCompound = onReadings
            .SelectMany(r => r.Vocabularies)
            .FirstOrDefault(v =>
                v.Word.Length >= 2 &&
                !string.Equals(v.Word, primaryUsage.SurfaceForm, StringComparison.Ordinal) &&
                !v.Hiragana.Contains('/'))
            ?? onReadings
                .SelectMany(r => r.Vocabularies)
                .FirstOrDefault(v =>
                    v.Word.Length >= 2 &&
                    !string.Equals(v.Word, primaryUsage.SurfaceForm, StringComparison.Ordinal));

        if (onCompound is not null)
        {
            string cleanHira = CleanPrimaryKana(onCompound.Hiragana);
            string onKana = CleanPrimaryKana(onReadings.FirstOrDefault()?.Reading);

            bool askReading = rng.Next(2) == 0 && groupCompoundReadingPool.Count >= 2;
            if (askReading && !string.IsNullOrWhiteSpace(cleanHira))
            {
                var options = BuildOptionList(cleanHira, groupCompoundReadingPool, groupCompoundReadingPool, choiceCount, StringComparer.Ordinal, rng);
                if (options.Count >= 2)
                {
                    return new KanjiLessonStepDto
                    {
                        StepType = KanjiLessonStepType.QuizVocab,
                        KanjiItemId = item.Id,
                        KanjiCharacter = item.Character,
                        HanViet = item.HanViet,
                        Instruction = "Từ ghép Hán tự đọc là...",
                        PromptPrimary = onCompound.Word,
                        PromptSecondary = onCompound.Meaning,
                        SpeakText = cleanHira,
                        CorrectAnswer = cleanHira,
                        Options = options,
                        ReadingRuleBadge = "Âm On • Ghép 2+ chữ Hán",
                        ReadingRuleKind = "On",
                        ExplanationNote = $"{onCompound.Word} ghép nhiều chữ Hán nên đọc theo Âm On ({onKana}): {cleanHira} ({onCompound.Meaning})."
                    };
                }
            }

            var meaningOptions = BuildOptionList(onCompound.Meaning, groupVocabMeaningPool, groupVocabMeaningPool, choiceCount, StringComparer.OrdinalIgnoreCase, rng);
            if (meaningOptions.Count >= 2)
            {
                return new KanjiLessonStepDto
                {
                    StepType = KanjiLessonStepType.QuizVocab,
                    KanjiItemId = item.Id,
                    KanjiCharacter = item.Character,
                    HanViet = item.HanViet,
                    Instruction = "Nghĩa của từ ghép...",
                    PromptPrimary = onCompound.Word,
                    PromptSecondary = cleanHira,
                    SpeakText = cleanHira,
                    CorrectAnswer = onCompound.Meaning,
                    Options = meaningOptions,
                    ReadingRuleBadge = "Âm On • Ghép 2+ chữ Hán",
                    ReadingRuleKind = "On",
                    ExplanationNote = $"{onCompound.Word} ({cleanHira}) ghép theo Âm On ({onKana}), nghĩa là \"{onCompound.Meaning}\"."
                };
            }
        }

        var otherVocab = item.Readings
            .SelectMany(r => r.Vocabularies)
            .FirstOrDefault(v => !string.Equals(v.Word, primaryUsage.SurfaceForm, StringComparison.Ordinal));

        if (otherVocab is null) return null;

        var fallbackOptions = BuildOptionList(otherVocab.Meaning, groupVocabMeaningPool, groupVocabMeaningPool, choiceCount, StringComparer.OrdinalIgnoreCase, rng);
        if (fallbackOptions.Count < 2) return null;

        string fallbackHira = CleanPrimaryKana(otherVocab.Hiragana);
        return new KanjiLessonStepDto
        {
            StepType = KanjiLessonStepType.QuizVocab,
            KanjiItemId = item.Id,
            KanjiCharacter = item.Character,
            HanViet = item.HanViet,
            Instruction = "Nghĩa của từ vựng...",
            PromptPrimary = otherVocab.Word,
            PromptSecondary = fallbackHira,
            SpeakText = fallbackHira,
            CorrectAnswer = otherVocab.Meaning,
            Options = fallbackOptions,
            ReadingRuleBadge = primaryUsage.RuleBadge,
            ReadingRuleKind = primaryUsage.RuleKind,
            ExplanationNote = $"{otherVocab.Word} ({fallbackHira}) = {otherVocab.Meaning}."
        };
    }

    private static List<string> BuildOptionList(
        string correct,
        List<string> primaryPool,
        List<string> fallbackPool,
        int targetCount,
        StringComparer comparer,
        Random rng)
    {
        int neededDistractors = Math.Max(1, targetCount - 1);
        var distractors = new List<string>();

        foreach (var candidate in primaryPool.OrderBy(_ => rng.Next()))
        {
            if (distractors.Count >= neededDistractors) break;
            if (!comparer.Equals(candidate, correct) && !distractors.Contains(candidate, comparer))
            {
                distractors.Add(candidate);
            }
        }

        if (distractors.Count < neededDistractors)
        {
            foreach (var candidate in fallbackPool.OrderBy(_ => rng.Next()))
            {
                if (distractors.Count >= neededDistractors) break;
                if (!comparer.Equals(candidate, correct) && !distractors.Contains(candidate, comparer))
                {
                    distractors.Add(candidate);
                }
            }
        }

        var options = new List<string>(distractors) { correct };
        ShuffleList(options);
        return options;
    }

    #endregion
}
