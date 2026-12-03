using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LearnNN_WebBlazor.Data;
using LearnNN_WebBlazor.Data.Entities;
using LearnNN_WebBlazor.Models.Kanji;
using Microsoft.EntityFrameworkCore;

namespace LearnNN_WebBlazor.Services;

/// <summary>
/// Implements Kanji group management, progress tracking, CRUD, study/quiz generation, and bulk JSON import/export via EF Core SQLite.
/// <para>VN: Triển khai nghiệp vụ quản lý nhóm Kanji, theo dõi tiến độ học, thêm/sửa/xóa, sinh bài ôn tập và nhập/xuất JSON hàng loạt qua EF Core SQLite.</para>
/// </summary>
public class KanjiService(
    IDbContextFactory<AppDbContext> dbFactory,
    ILogger<KanjiService> logger) : IKanjiService
{
    #region Constants & JSON Options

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

    #endregion

    #region Initialization & Seeding

    /// <inheritdoc />
    public async Task SeedDefaultN4IfEmptyAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        // If groups already exist, non-destructively sync newly added seed Kanji, vocabularies, and missing mnemonics
        if (await db.KanjiGroups.AnyAsync())
        {
            await SyncDefaultSeedAdditionsAndMnemonicsAsync(db);
            return;
        }

        string? seedPath = ResolveSeedFilePath();
        if (string.IsNullOrWhiteSpace(seedPath))
        {
            logger.LogWarning("Default kanji_n4.json seed file was not found; skipping initial Kanji seed.");
            return;
        }

        try
        {
            string rawJson = await File.ReadAllTextAsync(seedPath, Encoding.UTF8);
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
                logger.LogInformation("Seeded default Kanji N4 dataset: {KanjiCount} Kanji, {VocabCount} vocabularies.",
                    result.KanjiAdded, result.VocabulariesImported);
            }
            else
            {
                logger.LogWarning("Failed to seed Kanji N4 dataset: {Errors}", string.Join("; ", result.Errors));
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error while seeding default Kanji N4 data from {SeedPath}.", seedPath);
        }
    }

    #endregion

    #region Group Operations

    /// <inheritdoc />
    public async Task<List<KanjiGroupStatsDto>> GetGroupsWithStatsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        return await db.KanjiGroups
            .AsNoTracking()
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
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message, KanjiGroup? Group)> CreateGroupAsync(KanjiGroupFormModel model)
    {
        string trimmedName = model.Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return (false, "Tên nhóm Kanji không được để trống.", null);
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        bool exists = await db.KanjiGroups.AnyAsync(g => g.Name.ToLower() == trimmedName.ToLower());
        if (exists)
        {
            return (false, $"Nhóm \"{trimmedName}\" đã tồn tại.", null);
        }

        int nextOrder = (await db.KanjiGroups.MaxAsync(g => (int?)g.DisplayOrder) ?? -1) + 1;

        var group = new KanjiGroup
        {
            Name = trimmedName,
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            DisplayOrder = nextOrder,
            CreatedAt = DateTime.UtcNow
        };

        db.KanjiGroups.Add(group);
        await db.SaveChangesAsync();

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

        await using var db = await dbFactory.CreateDbContextAsync();

        var group = await db.KanjiGroups.FindAsync(model.Id);
        if (group is null)
        {
            return (false, "Không tìm thấy nhóm Kanji cần sửa.");
        }

        bool duplicate = await db.KanjiGroups.AnyAsync(g => g.Id != model.Id && g.Name.ToLower() == trimmedName.ToLower());
        if (duplicate)
        {
            return (false, $"Tên nhóm \"{trimmedName}\" đã được sử dụng.");
        }

        group.Name = trimmedName;
        group.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
        group.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return (true, $"Đã cập nhật nhóm \"{group.Name}\".");
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> DeleteGroupAsync(int groupId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var group = await db.KanjiGroups.FindAsync(groupId);
        if (group is null)
        {
            return (false, "Không tìm thấy nhóm Kanji cần xóa.");
        }

        string name = group.Name;
        db.KanjiGroups.Remove(group);
        await db.SaveChangesAsync();

        return (true, $"Đã xóa nhóm \"{name}\" cùng toàn bộ chữ Kanji bên trong.");
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> ResetGroupProgressAsync(int groupId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var items = await db.KanjiItems.Where(k => k.KanjiGroupId == groupId).ToListAsync();
        if (items.Count == 0)
        {
            return (false, "Nhóm này chưa có chữ Kanji nào.");
        }

        foreach (var item in items)
        {
            item.IsLearned = false;
            item.LearnedAt = null;
        }

        await db.SaveChangesAsync();
        return (true, $"Đã đặt lại tiến độ học của {items.Count} chữ Kanji về Chưa học.");
    }

    #endregion

    #region Kanji Query & Progress Operations

    /// <inheritdoc />
    public async Task<List<KanjiGridCellDto>> GetGridCellsAsync(int? groupId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var query = db.KanjiItems
            .AsNoTracking()
            .Include(k => k.Readings)
                .ThenInclude(r => r.Vocabularies)
            .AsQueryable();

        if (groupId.HasValue && groupId.Value > 0)
        {
            query = query.Where(k => k.KanjiGroupId == groupId.Value);
        }

        var entities = await query
            .OrderBy(k => k.KanjiGroupId)
            .ThenBy(k => k.DisplayOrder)
            .ThenBy(k => k.Id)
            .ToListAsync();

        return entities.Select(BuildGridCell).ToList();
    }

    /// <inheritdoc />
    public async Task<KanjiItem?> GetKanjiDetailAsync(int kanjiId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var item = await db.KanjiItems
            .AsNoTracking()
            .Include(k => k.KanjiGroup)
            .Include(k => k.Readings)
                .ThenInclude(r => r.Vocabularies)
            .FirstOrDefaultAsync(k => k.Id == kanjiId);

        if (item is not null)
        {
            item.Readings = item.Readings
                .OrderBy(r => r.ReadingType == "On" ? 0 : 1)
                .ThenBy(r => r.DisplayOrder)
                .ThenBy(r => r.Id)
                .ToList();

            foreach (var reading in item.Readings)
            {
                reading.Vocabularies = reading.Vocabularies
                    .OrderBy(v => v.DisplayOrder)
                    .ThenBy(v => v.Id)
                    .ToList();
            }
        }

        return item;
    }

    /// <inheritdoc />
    public async Task<List<KanjiGridCellDto>> GetGroupKanjiSequenceAsync(int groupId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        return await db.KanjiItems
            .AsNoTracking()
            .Where(k => k.KanjiGroupId == groupId)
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
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<List<KanjiItem>> GetKanjiItemsWithDetailsAsync(
        int? groupId,
        KanjiProgressFilter filter = KanjiProgressFilter.All,
        bool shuffle = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var query = db.KanjiItems
            .AsNoTracking()
            .Include(k => k.KanjiGroup)
            .Include(k => k.Readings)
                .ThenInclude(r => r.Vocabularies)
            .AsQueryable();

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

        var items = await query
            .OrderBy(k => k.KanjiGroupId)
            .ThenBy(k => k.DisplayOrder)
            .ThenBy(k => k.Id)
            .ToListAsync();

        foreach (var item in items)
        {
            item.Readings = item.Readings
                .OrderBy(r => r.ReadingType == "On" ? 0 : 1)
                .ThenBy(r => r.DisplayOrder)
                .ThenBy(r => r.Id)
                .ToList();

            foreach (var reading in item.Readings)
            {
                reading.Vocabularies = reading.Vocabularies
                    .OrderBy(v => v.DisplayOrder)
                    .ThenBy(v => v.Id)
                    .ToList();
            }
        }

        if (shuffle && items.Count > 1)
        {
            ShuffleList(items);
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<bool> ToggleLearnedAsync(int kanjiId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var item = await db.KanjiItems.FindAsync(kanjiId);
        if (item is null)
        {
            return false;
        }

        item.IsLearned = !item.IsLearned;
        item.LearnedAt = item.IsLearned ? DateTime.UtcNow : null;
        item.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
        return item.IsLearned;
    }

    /// <inheritdoc />
    public async Task SetLearnedAsync(int kanjiId, bool isLearned)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var item = await db.KanjiItems.FindAsync(kanjiId);
        if (item is null)
        {
            return;
        }

        item.IsLearned = isLearned;
        item.LearnedAt = isLearned ? DateTime.UtcNow : null;
        item.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
    }

    /// <inheritdoc />
    public async Task<(int WriteCount, bool IsLearned)> RecordWritePracticeAsync(int kanjiId, bool markLearned = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var item = await db.KanjiItems.FindAsync(kanjiId);
        if (item is null)
        {
            return (0, false);
        }

        item.WriteCount += 1;
        if (markLearned && !item.IsLearned)
        {
            item.IsLearned = true;
            item.LearnedAt = DateTime.UtcNow;
        }
        item.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync();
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

        await using var db = await dbFactory.CreateDbContextAsync();

        bool groupExists = await db.KanjiGroups.AnyAsync(g => g.Id == model.KanjiGroupId);
        if (!groupExists)
        {
            return (false, "Nhóm Kanji được chọn không tồn tại.", null);
        }

        bool duplicate = await db.KanjiItems.AnyAsync(k =>
            k.KanjiGroupId == model.KanjiGroupId && k.Character == character);
        if (duplicate)
        {
            return (false, $"Chữ Kanji \"{character}\" đã tồn tại trong nhóm này.", null);
        }

        int nextOrder = (await db.KanjiItems
            .Where(k => k.KanjiGroupId == model.KanjiGroupId)
            .MaxAsync(k => (int?)k.DisplayOrder) ?? -1) + 1;

        var entity = new KanjiItem
        {
            KanjiGroupId = model.KanjiGroupId,
            Character = character,
            HanViet = hanViet,
            MeaningNote = string.IsNullOrWhiteSpace(model.MeaningNote) ? null : model.MeaningNote.Trim(),
            Mnemonic = string.IsNullOrWhiteSpace(model.Mnemonic) ? null : model.Mnemonic.Trim(),
            DisplayOrder = nextOrder,
            IsLearned = model.IsLearned,
            LearnedAt = model.IsLearned ? DateTime.UtcNow : null,
            CreatedAt = DateTime.UtcNow,
            Readings = BuildReadingEntitiesFromForm(model.Readings)
        };

        db.KanjiItems.Add(entity);
        await db.SaveChangesAsync();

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

        await using var db = await dbFactory.CreateDbContextAsync();

        var existing = await db.KanjiItems
            .Include(k => k.Readings)
                .ThenInclude(r => r.Vocabularies)
            .FirstOrDefaultAsync(k => k.Id == model.Id);

        if (existing is null)
        {
            return (false, "Không tìm thấy chữ Kanji cần cập nhật.");
        }

        bool duplicate = await db.KanjiItems.AnyAsync(k =>
            k.Id != model.Id &&
            k.KanjiGroupId == model.KanjiGroupId &&
            k.Character == character);
        if (duplicate)
        {
            return (false, $"Chữ Kanji \"{character}\" đã tồn tại trong nhóm đích.");
        }

        // Replace nested readings and vocabularies cleanly within one SaveChanges transaction
        existing.KanjiGroupId = model.KanjiGroupId;
        existing.Character = character;
        existing.HanViet = hanViet;
        existing.MeaningNote = string.IsNullOrWhiteSpace(model.MeaningNote) ? null : model.MeaningNote.Trim();
        existing.Mnemonic = string.IsNullOrWhiteSpace(model.Mnemonic) ? null : model.Mnemonic.Trim();
        existing.IsLearned = model.IsLearned;
        existing.LearnedAt = model.IsLearned ? (existing.LearnedAt ?? DateTime.UtcNow) : null;
        existing.UpdatedAt = DateTime.UtcNow;

        db.KanjiReadings.RemoveRange(existing.Readings);
        existing.Readings = BuildReadingEntitiesFromForm(model.Readings);

        await db.SaveChangesAsync();
        return (true, $"Đã cập nhật chữ Kanji \"{existing.Character}\" ({existing.HanViet}).");
    }

    /// <inheritdoc />
    public async Task<(bool Success, string Message)> DeleteKanjiAsync(int kanjiId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var item = await db.KanjiItems.FindAsync(kanjiId);
        if (item is null)
        {
            return (false, "Không tìm thấy chữ Kanji cần xóa.");
        }

        string label = $"{item.Character} ({item.HanViet})";
        db.KanjiItems.Remove(item);
        await db.SaveChangesAsync();

        return (true, $"Đã xóa chữ Kanji {label}.");
    }

    #endregion

    #region Bulk JSON Import & Export

    /// <inheritdoc />
    public async Task<KanjiImportPreviewDto> PreviewJsonImportAsync(string rawJson, KanjiImportOptions options)
    {
        var preview = new KanjiImportPreviewDto();

        // A. Parse JSON payload into normalized group bundles
        var parsed = ParseJsonPayload(rawJson, options);
        preview.DetectedFormat = parsed.DetectedFormat;
        preview.Errors.AddRange(parsed.Errors);
        preview.Warnings.AddRange(parsed.Warnings);

        if (parsed.Errors.Count > 0 || parsed.Bundles.Count == 0)
        {
            preview.IsValid = false;
            return preview;
        }

        // B. Cross-check against existing database groups and Kanji characters
        await using var db = await dbFactory.CreateDbContextAsync();

        var existingGroups = await db.KanjiGroups
            .AsNoTracking()
            .Include(g => g.KanjiItems)
            .ToListAsync();

        var existingById = existingGroups.ToDictionary(g => g.Id);
        var existingByName = existingGroups.ToDictionary(g => g.Name.Trim().ToLowerInvariant());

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
                if (existingChars.Contains(item.Kanji))
                {
                    dupCount++;
                }
                else
                {
                    newCount++;
                }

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

        // A. Parse and validate incoming payload
        var parsed = ParseJsonPayload(rawJson, options);
        if (parsed.Errors.Count > 0 || parsed.Bundles.Count == 0)
        {
            result.Success = false;
            result.Errors.AddRange(parsed.Errors);
            result.Message = parsed.Errors.FirstOrDefault() ?? "Không có dữ liệu Kanji hợp lệ để nhập.";
            return result;
        }

        // B. Persist groups and Kanji inside a single atomic SQLite transaction
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        try
        {
            int nextGroupOrder = (await db.KanjiGroups.MaxAsync(g => (int?)g.DisplayOrder) ?? -1) + 1;

            foreach (var bundle in parsed.Bundles)
            {
                // I. Resolve or create target KanjiGroup
                KanjiGroup? targetGroup = null;

                if (options.TargetMode == KanjiImportTargetMode.ExistingGroup && options.ExistingGroupId.HasValue)
                {
                    targetGroup = await db.KanjiGroups
                        .Include(g => g.KanjiItems)
                            .ThenInclude(k => k.Readings)
                                .ThenInclude(r => r.Vocabularies)
                        .FirstOrDefaultAsync(g => g.Id == options.ExistingGroupId.Value);

                    if (targetGroup is null)
                    {
                        throw new InvalidOperationException("Nhóm Kanji đích đã chọn không tồn tại.");
                    }
                }
                else
                {
                    string normalizedName = bundle.Name.Trim().ToLowerInvariant();
                    targetGroup = await db.KanjiGroups
                        .Include(g => g.KanjiItems)
                            .ThenInclude(k => k.Readings)
                                .ThenInclude(r => r.Vocabularies)
                        .FirstOrDefaultAsync(g => g.Name.ToLower() == normalizedName);

                    if (targetGroup is null)
                    {
                        targetGroup = new KanjiGroup
                        {
                            Name = bundle.Name.Trim(),
                            Description = string.IsNullOrWhiteSpace(bundle.Description) ? null : bundle.Description.Trim(),
                            DisplayOrder = nextGroupOrder++,
                            CreatedAt = DateTime.UtcNow
                        };
                        db.KanjiGroups.Add(targetGroup);
                        await db.SaveChangesAsync();
                        result.GroupsCreated++;
                    }
                }

                result.PrimaryGroupId ??= targetGroup.Id;

                var existingMap = targetGroup.KanjiItems.ToDictionary(k => k.Character, StringComparer.Ordinal);
                int nextKanjiOrder = targetGroup.KanjiItems.Count > 0
                    ? targetGroup.KanjiItems.Max(k => k.DisplayOrder) + 1
                    : 0;

                // II. Insert or update each Kanji item in order
                foreach (var dto in bundle.Items)
                {
                    if (existingMap.TryGetValue(dto.Kanji, out var existingItem))
                    {
                        if (options.DuplicateStrategy == KanjiDuplicateStrategy.Skip)
                        {
                            result.KanjiSkipped++;
                            continue;
                        }

                        // Update metadata & readings while preserving IsLearned and WriteCount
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

                        db.KanjiReadings.RemoveRange(existingItem.Readings);
                        var updatedReadings = BuildReadingEntitiesFromJson(dto);
                        existingItem.Readings = updatedReadings;

                        result.KanjiUpdated++;
                        result.VocabulariesImported += updatedReadings.Sum(r => r.Vocabularies.Count);
                    }
                    else
                    {
                        var newReadings = BuildReadingEntitiesFromJson(dto);
                        var newItem = new KanjiItem
                        {
                            KanjiGroupId = targetGroup.Id,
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

                        db.KanjiItems.Add(newItem);
                        existingMap[dto.Kanji] = newItem;

                        result.KanjiAdded++;
                        result.VocabulariesImported += newReadings.Sum(r => r.Vocabularies.Count);
                    }
                }

                await db.SaveChangesAsync();
            }

            await transaction.CommitAsync();

            result.Success = true;
            result.Message = $"Nhập thành công: +{result.KanjiAdded} chữ mới"
                + (result.KanjiUpdated > 0 ? $", cập nhật {result.KanjiUpdated} chữ" : "")
                + (result.KanjiSkipped > 0 ? $", bỏ qua {result.KanjiSkipped} chữ trùng" : "")
                + $" ({result.VocabulariesImported} từ vựng).";
            return result;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            logger.LogError(ex, "Bulk Kanji JSON import failed and was rolled back.");
            result.Success = false;
            result.Errors.Add($"Lỗi khi lưu dữ liệu: {ex.Message}");
            result.Message = $"Nhập dữ liệu thất bại: {ex.Message}";
            return result;
        }
    }

    /// <inheritdoc />
    public async Task<(string FileName, string JsonContent)> ExportGroupToJsonAsync(int groupId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var group = await db.KanjiGroups
            .AsNoTracking()
            .Include(g => g.KanjiItems)
                .ThenInclude(k => k.Readings)
                    .ThenInclude(r => r.Vocabularies)
            .FirstOrDefaultAsync(g => g.Id == groupId);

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
        await using var db = await dbFactory.CreateDbContextAsync();

        var groups = await db.KanjiGroups
            .AsNoTracking()
            .Include(g => g.KanjiItems)
                .ThenInclude(k => k.Readings)
                    .ThenInclude(r => r.Vocabularies)
            .OrderBy(g => g.DisplayOrder)
            .ThenBy(g => g.Id)
            .ToListAsync();

        var root = new KanjiMultiGroupJsonDto
        {
            Groups = groups.Select(g => new KanjiJsonGroupBundleDto
            {
                Name = g.Name,
                Description = g.Description,
                Items = g.KanjiItems
                    .OrderBy(k => k.DisplayOrder)
                    .ThenBy(k => k.Id)
                    .Select(MapEntityToJsonDto)
                    .ToList()
            }).ToList()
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

        // Load broader distractor pool from the whole group (or all groups) so 4 choices remain rich even with small filtered sets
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
            if (questions.Count >= maxQuestions)
            {
                break;
            }

            var itemVocabs = item.Readings.SelectMany(r => r.Vocabularies).ToList();

            // Determine concrete question style for this item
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

        // Resolve linguistically accurate Japanese usage (Standalone Kun, Okurigana Kun, Standalone On, or Compound On)
        var allUsages = allGroupItems.ToDictionary(k => k.Id, ResolveCanonicalUsage);
        var lessonUsages = lessonItems.Select(k => allUsages[k.Id]).ToList();

        // Build clean Hiragana/Kana distractor pools with zero dictionary dots (.)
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

        // Full guided memory curriculum (interleaved progressive scaffolding matching visual examples):
        // Phase A: Introduce first 2 Kanji with guided tracing, then immediate 2-choice reading & Hán Việt checks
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

        // Phase B: Introduce remaining Kanji (3rd..5th) with guided tracing followed by progressively wider recognition checks
        for (int i = firstBatchCount; i < lessonItems.Count; i++)
        {
            var item = lessonItems[i];
            var usage = allUsages[item.Id];
            int choiceCount = Math.Min(4, i + 1);
            steps.Add(BuildWriteStep(item, usage, isRecall: false));
            steps.Add(BuildLessonReadingQuizStep(item, usage, lessonReadings, groupReadingPool, choiceCount, rng));
            steps.Add(BuildLessonHanVietQuizStep(item, usage, lessonHanViets, groupHanVietPool, choiceCount, rng));
        }

        // Phase C: Compound On-yomi / vocabulary reinforcement (contrasts standalone Kun vs compound On readings)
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

        // Phase D: Memory recall writing round (guide hidden by default; auto-hints if missed twice)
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

    private async Task SyncDefaultSeedAdditionsAndMnemonicsAsync(AppDbContext db)
    {
        string? seedPath = ResolveSeedFilePath();
        if (string.IsNullOrWhiteSpace(seedPath))
        {
            return;
        }

        try
        {
            string rawJson = await File.ReadAllTextAsync(seedPath, Encoding.UTF8);
            var seedItems = JsonSerializer.Deserialize<List<KanjiJsonItemDto>>(rawJson.Trim().TrimStart('\uFEFF'), ReadJsonOptions);
            if (seedItems is null || seedItems.Count == 0)
            {
                return;
            }

            bool changed = false;

            // A. Non-destructively sync new Kanji and missing vocabularies into the default "Kanji N4" group while keeping progress intact
            var defaultGroup = await db.KanjiGroups
                .Include(g => g.KanjiItems)
                    .ThenInclude(k => k.Readings)
                        .ThenInclude(r => r.Vocabularies)
                .FirstOrDefaultAsync(g => g.Name.ToLower() == "kanji n4");

            if (defaultGroup is not null)
            {
                if (defaultGroup.Description is not null && defaultGroup.Description.StartsWith("145 chữ Kanji", StringComparison.Ordinal))
                {
                    defaultGroup.Description = "563 chữ Kanji N4 mở rộng kèm âm On/Kun, cách nhớ và từ vựng ghép";
                    changed = true;
                }

                var existingMap = defaultGroup.KanjiItems.ToDictionary(k => k.Character, StringComparer.Ordinal);
                int nextOrder = defaultGroup.KanjiItems.Count > 0
                    ? defaultGroup.KanjiItems.Max(k => k.DisplayOrder) + 1
                    : 0;

                int addedKanji = 0;
                int addedVocab = 0;

                foreach (var dto in seedItems)
                {
                    string ch = dto.Kanji?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(ch)) continue;

                    if (!existingMap.TryGetValue(ch, out var existingItem))
                    {
                        var newReadings = BuildReadingEntitiesFromJson(dto);
                        var newItem = new KanjiItem
                        {
                            KanjiGroupId = defaultGroup.Id,
                            Character = ch,
                            HanViet = (dto.HanViet ?? "?").Trim().ToUpperInvariant(),
                            MeaningNote = string.IsNullOrWhiteSpace(dto.MeaningNote) ? null : dto.MeaningNote.Trim(),
                            Mnemonic = string.IsNullOrWhiteSpace(dto.CachNho) ? null : dto.CachNho.Trim(),
                            DisplayOrder = nextOrder++,
                            IsLearned = false,
                            WriteCount = 0,
                            CreatedAt = DateTime.UtcNow,
                            Readings = newReadings
                        };
                        db.KanjiItems.Add(newItem);
                        existingMap[ch] = newItem;
                        addedKanji++;
                        addedVocab += newReadings.Sum(r => r.Vocabularies.Count);
                        changed = true;
                    }
                    else
                    {
                        var existingWords = existingItem.Readings
                            .SelectMany(r => r.Vocabularies)
                            .Select(v => v.Word)
                            .ToHashSet(StringComparer.Ordinal);

                        int nextReadingOrder = existingItem.Readings.Count > 0
                            ? existingItem.Readings.Max(r => r.DisplayOrder) + 1
                            : 0;

                        foreach (var (rtype, rlist) in new[] { ("On", dto.AmOn ?? []), ("Kun", dto.AmKun ?? []) })
                        {
                            foreach (var rdto in rlist)
                            {
                                string rText = string.IsNullOrWhiteSpace(rdto.Am) ? "-" : rdto.Am.Trim();
                                var targetReading = existingItem.Readings.FirstOrDefault(r =>
                                    r.ReadingType.Equals(rtype, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(r.Reading, rText, StringComparison.Ordinal));

                                foreach (var vdto in rdto.TuVung ?? [])
                                {
                                    string word = vdto.Kanji?.Trim() ?? string.Empty;
                                    if (string.IsNullOrWhiteSpace(word) || !existingWords.Add(word))
                                    {
                                        continue;
                                    }

                                    if (targetReading is null)
                                    {
                                        targetReading = new KanjiReading
                                        {
                                            KanjiItemId = existingItem.Id,
                                            ReadingType = rtype,
                                            Reading = rText,
                                            DisplayOrder = nextReadingOrder++,
                                            Vocabularies = new List<KanjiVocabulary>()
                                        };
                                        existingItem.Readings.Add(targetReading);
                                    }

                                    int nextVocabOrder = targetReading.Vocabularies.Count > 0
                                        ? targetReading.Vocabularies.Max(v => v.DisplayOrder) + 1
                                        : 0;

                                    targetReading.Vocabularies.Add(new KanjiVocabulary
                                    {
                                        Word = word,
                                        Hiragana = vdto.Hiragana?.Trim() ?? string.Empty,
                                        Meaning = vdto.TiengViet?.Trim() ?? string.Empty,
                                        DisplayOrder = nextVocabOrder
                                    });
                                    addedVocab++;
                                    changed = true;
                                }
                            }
                        }
                    }
                }

                if (addedKanji > 0 || addedVocab > 0)
                {
                    logger.LogInformation("Synced default Kanji N4 group from seed: +{AddedKanji} Kanji, +{AddedVocab} vocabularies.",
                        addedKanji, addedVocab);
                }
            }

            // B. Backfill missing Mazii-style mnemonics across any group
            bool hasMissingMnemonic = await db.KanjiItems.AnyAsync(k => k.Mnemonic == null || k.Mnemonic == "");
            if (hasMissingMnemonic)
            {
                var mnemonicByChar = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var dto in seedItems)
                {
                    string ch = dto.Kanji?.Trim() ?? string.Empty;
                    string mnemonic = dto.CachNho?.Trim() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(ch) && !string.IsNullOrWhiteSpace(mnemonic))
                    {
                        mnemonicByChar.TryAdd(ch, mnemonic);
                    }
                }

                if (mnemonicByChar.Count > 0)
                {
                    var missingItems = await db.KanjiItems
                        .Where(k => k.Mnemonic == null || k.Mnemonic == "")
                        .ToListAsync();

                    int updatedMnemonics = 0;
                    foreach (var item in missingItems)
                    {
                        if (mnemonicByChar.TryGetValue(item.Character, out var mnemonic))
                        {
                            item.Mnemonic = mnemonic;
                            updatedMnemonics++;
                            changed = true;
                        }
                    }

                    if (updatedMnemonics > 0)
                    {
                        logger.LogInformation("Backfilled Mazii-style mnemonics for {Count} existing Kanji items from seed data.", updatedMnemonics);
                    }
                }
            }

            if (changed)
            {
                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Skipped non-fatal seed sync/backfill from {SeedPath}.", seedPath);
        }
    }

    private static string? ResolveSeedFilePath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Data", "Seed", "kanji_n4.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "Data", "Seed", "kanji_n4.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "Source", "Data", "Seed", "kanji_n4.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "..", "CrawData", "nihongo", "kanji_n4.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "CrawData", "nihongo", "kanji_n4.json")
        };

        return candidates.FirstOrDefault(File.Exists);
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

    private static List<KanjiReading> BuildReadingEntitiesFromForm(List<KanjiReadingFormModel> readings)
    {
        var result = new List<KanjiReading>();
        int order = 0;

        foreach (var r in readings)
        {
            string readingText = r.Reading.Trim();
            var validVocabs = r.Vocabularies
                .Where(v => !string.IsNullOrWhiteSpace(v.Word) || !string.IsNullOrWhiteSpace(v.Meaning))
                .Select((v, idx) => new KanjiVocabulary
                {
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
                ReadingType = r.ReadingType.Equals("Kun", StringComparison.OrdinalIgnoreCase) ? "Kun" : "On",
                Reading = string.IsNullOrWhiteSpace(readingText) ? "-" : readingText,
                DisplayOrder = order++,
                Vocabularies = validVocabs
            });
        }

        return result;
    }

    private static List<KanjiReading> BuildReadingEntitiesFromJson(KanjiJsonItemDto dto)
    {
        var result = new List<KanjiReading>();
        int order = 0;

        foreach (var on in dto.AmOn ?? [])
        {
            if (string.IsNullOrWhiteSpace(on.Am) && (on.TuVung is null || on.TuVung.Count == 0))
            {
                continue;
            }

            result.Add(new KanjiReading
            {
                ReadingType = "On",
                Reading = string.IsNullOrWhiteSpace(on.Am) ? "-" : on.Am.Trim(),
                DisplayOrder = order++,
                Vocabularies = BuildVocabEntitiesFromJson(on.TuVung)
            });
        }

        foreach (var kun in dto.AmKun ?? [])
        {
            if (string.IsNullOrWhiteSpace(kun.Am) && (kun.TuVung is null || kun.TuVung.Count == 0))
            {
                continue;
            }

            result.Add(new KanjiReading
            {
                ReadingType = "Kun",
                Reading = string.IsNullOrWhiteSpace(kun.Am) ? "-" : kun.Am.Trim(),
                DisplayOrder = order++,
                Vocabularies = BuildVocabEntitiesFromJson(kun.TuVung)
            });
        }

        return result;
    }

    private static List<KanjiVocabulary> BuildVocabEntitiesFromJson(List<KanjiJsonVocabDto>? vocabs)
    {
        if (vocabs is null || vocabs.Count == 0)
        {
            return new List<KanjiVocabulary>();
        }

        var list = new List<KanjiVocabulary>(vocabs.Count);
        int idx = 0;

        foreach (var v in vocabs)
        {
            string word = v.Kanji?.Trim() ?? string.Empty;
            string hiragana = v.Hiragana?.Trim() ?? string.Empty;
            string meaning = v.TiengViet?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(word) && string.IsNullOrWhiteSpace(meaning))
            {
                continue;
            }

            list.Add(new KanjiVocabulary
            {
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
                    .Select(v => new KanjiJsonVocabDto
                    {
                        Kanji = v.Word,
                        Hiragana = v.Hiragana,
                        TiengViet = v.Meaning
                    })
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
                    .Select(v => new KanjiJsonVocabDto
                    {
                        Kanji = v.Word,
                        Hiragana = v.Hiragana,
                        TiengViet = v.Meaning
                    })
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

        // Strip UTF-8 BOM if present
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
                    {
                        jsonGroupName = nProp.GetString();
                    }
                    else if (TryGetPropertyCaseInsensitive(root, "groupName", out var gnProp) && gnProp.ValueKind == JsonValueKind.String)
                    {
                        jsonGroupName = gnProp.GetString();
                    }

                    string? jsonDesc = null;
                    if (TryGetPropertyCaseInsensitive(root, "description", out var dProp) && dProp.ValueKind == JsonValueKind.String)
                    {
                        jsonDesc = dProp.GetString();
                    }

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
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
            else if (c == ' ' || c == '-' || c == '_')
            {
                sb.Append('_');
            }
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

    /// <summary>
    /// Normalized canonical Japanese usage for a Kanji following authentic On'yomi / Kun'yomi rules:
    /// 1) Standalone Kanji with Kun reading (e.g. 昼 -> ひる)
    /// 2) Standalone Kanji with On reading (e.g. 肉 -> にく)
    /// 3) Kanji + Okurigana Hiragana with Kun reading (e.g. 明るい -> あかるい)
    /// 4) Multi-Kanji compound word with On reading (e.g. 曜日 -> ようび) or Kun compound (e.g. 夕方 -> ゆうがた)
    /// </summary>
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
        var kunReadings = item.Readings
            .Where(r => r.ReadingType.Equals("Kun", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var onReadings = item.Readings
            .Where(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var kunVocabs = kunReadings.SelectMany(r => r.Vocabularies).ToList();
        var onVocabs = onReadings.SelectMany(r => r.Vocabularies).ToList();

        // Compute the exact reading to display & speak when this Kanji stands alone (Kun preferred, else On)
        string rawKunStandalone = CleanPrimaryKana(kunReadings.FirstOrDefault()?.Reading);
        string rawOnStandalone = CleanPrimaryKana(onReadings.FirstOrDefault()?.Reading);
        bool hasKunStandalone = !string.IsNullOrWhiteSpace(rawKunStandalone);
        string standaloneReading = hasKunStandalone ? rawKunStandalone : rawOnStandalone;
        string standaloneRuleKind = hasKunStandalone ? "Kun" : "On";
        string standaloneRuleBadge = hasKunStandalone ? "Âm Kun • Đứng 1 mình" : "Âm On • Âm đọc gốc Hán";

        // 1. Standalone Kanji read by Kun'yomi (e.g., 朝 -> あさ, 昼 -> ひる, 夜 -> よる)
        var standaloneKun = kunVocabs.FirstOrDefault(v => string.Equals(v.Word, item.Character, StringComparison.Ordinal));
        if (standaloneKun is not null)
        {
            string reading = CleanPrimaryKana(standaloneKun.Hiragana);
            string meaning = standaloneKun.Meaning.Trim();
            string onSummary = BuildOnCompoundSummary(onReadings);
            return new CanonicalKanjiUsage(
                SurfaceForm: standaloneKun.Word,
                Reading: reading,
                StandaloneReading: reading,
                StandaloneRuleBadge: "Âm Kun • Đứng 1 mình",
                StandaloneRuleKind: "Kun",
                MeaningOption: $"{meaning} ({item.HanViet})",
                MeaningPlain: meaning,
                RuleBadge: "Âm Kun • Đứng 1 mình",
                RuleKind: "Kun",
                SpeakText: reading,
                ExplanationNote: $"{item.Character} ({item.HanViet}) đứng 1 mình đọc theo Âm Kun là {reading} ({meaning})." + onSummary);
        }

        // 2. Standalone Kanji read by On'yomi (e.g., 肉 -> にく, 服 -> ふく, 楽 -> らく)
        var standaloneOn = onVocabs.FirstOrDefault(v => string.Equals(v.Word, item.Character, StringComparison.Ordinal));
        if (standaloneOn is not null)
        {
            string reading = CleanPrimaryKana(standaloneOn.Hiragana);
            string meaning = standaloneOn.Meaning.Trim();
            return new CanonicalKanjiUsage(
                SurfaceForm: standaloneOn.Word,
                Reading: reading,
                StandaloneReading: reading,
                StandaloneRuleBadge: "Âm On • Đứng 1 mình",
                StandaloneRuleKind: "On",
                MeaningOption: $"{meaning} ({item.HanViet})",
                MeaningPlain: meaning,
                RuleBadge: "Âm On • Đứng 1 mình",
                RuleKind: "On",
                SpeakText: reading,
                ExplanationNote: $"{item.Character} ({item.HanViet}) đứng độc lập đọc theo Âm On là {reading} ({meaning}).");
        }

        // 3. Kanji + Okurigana Hiragana read by Kun'yomi (e.g., 明るい -> あかるい, 去る -> さる)
        var okuriganaKun = kunVocabs.FirstOrDefault(v => IsOkuriganaKunWord(v.Word, item.Character));
        if (okuriganaKun is not null)
        {
            string reading = CleanPrimaryKana(okuriganaKun.Hiragana);
            string meaning = okuriganaKun.Meaning.Trim();
            string onSummary = BuildOnCompoundSummary(onReadings);
            return new CanonicalKanjiUsage(
                SurfaceForm: okuriganaKun.Word,
                Reading: reading,
                StandaloneReading: reading,
                StandaloneRuleBadge: "Âm Kun • Kèm Hiragana",
                StandaloneRuleKind: "Kun",
                MeaningOption: $"{meaning} ({item.HanViet})",
                MeaningPlain: meaning,
                RuleBadge: "Âm Kun • Kèm Hiragana",
                RuleKind: "Kun",
                SpeakText: reading,
                ExplanationNote: $"{okuriganaKun.Word} có đuôi Hiragana (Okurigana) nên đọc theo Âm Kun là {reading} ({meaning})." + onSummary);
        }

        // 4. Compound word read by On'yomi (e.g., 曜日 -> ようび, 今度 -> こんど, 銀行 -> ぎんこう)
        var compoundOn = onVocabs.FirstOrDefault(v => !v.Hiragana.Contains('/')) ?? onVocabs.FirstOrDefault();
        if (compoundOn is not null)
        {
            string reading = CleanPrimaryKana(compoundOn.Hiragana);
            string meaning = compoundOn.Meaning.Trim();
            string onKana = CleanPrimaryKana(onReadings.FirstOrDefault()?.Reading ?? "");
            return new CanonicalKanjiUsage(
                SurfaceForm: compoundOn.Word,
                Reading: reading,
                StandaloneReading: standaloneReading,
                StandaloneRuleBadge: standaloneRuleBadge,
                StandaloneRuleKind: standaloneRuleKind,
                MeaningOption: $"{meaning} ({item.HanViet})",
                MeaningPlain: meaning,
                RuleBadge: "Âm On • Từ ghép Hán tự",
                RuleKind: "On",
                SpeakText: reading,
                ExplanationNote: $"{compoundOn.Word} là từ ghép Hán tự nên {item.Character} ({item.HanViet}) đọc theo Âm On ({onKana}) → {reading} ({meaning}).");
        }

        // 5. Pure Japanese compound word with Kun'yomi (e.g., 夕方 -> ゆうがた)
        var compoundKun = kunVocabs.FirstOrDefault();
        if (compoundKun is not null)
        {
            string reading = CleanPrimaryKana(compoundKun.Hiragana);
            string meaning = compoundKun.Meaning.Trim();
            return new CanonicalKanjiUsage(
                SurfaceForm: compoundKun.Word,
                Reading: reading,
                StandaloneReading: standaloneReading,
                StandaloneRuleBadge: standaloneRuleBadge,
                StandaloneRuleKind: standaloneRuleKind,
                MeaningOption: $"{meaning} ({item.HanViet})",
                MeaningPlain: meaning,
                RuleBadge: "Âm Kun • Từ ghép thuần Nhật",
                RuleKind: "Kun",
                SpeakText: reading,
                ExplanationNote: $"{compoundKun.Word} đọc theo Âm Kun là {reading} ({meaning}).");
        }

        // 6. Fallback when custom user-entered Kanji has readings but no vocabulary entries yet
        string chosenReading = !string.IsNullOrWhiteSpace(standaloneReading) ? standaloneReading : item.HanViet;
        string plainMeaning = !string.IsNullOrWhiteSpace(item.MeaningNote) ? item.MeaningNote.Trim() : item.HanViet;

        return new CanonicalKanjiUsage(
            SurfaceForm: item.Character,
            Reading: chosenReading,
            StandaloneReading: chosenReading,
            StandaloneRuleBadge: standaloneRuleBadge,
            StandaloneRuleKind: standaloneRuleKind,
            MeaningOption: string.IsNullOrWhiteSpace(item.MeaningNote) ? item.HanViet : $"{item.MeaningNote.Trim()} ({item.HanViet})",
            MeaningPlain: plainMeaning,
            RuleBadge: standaloneRuleBadge,
            RuleKind: standaloneRuleKind,
            SpeakText: chosenReading,
            ExplanationNote: $"{item.Character} ({item.HanViet}) có cách đọc {(hasKunStandalone ? "Âm Kun" : "Âm On")}: {chosenReading}.");
    }

    /// <summary>
    /// Checks whether a vocabulary word is a Kanji + Hiragana okurigana form (e.g. 明るい, 去る, 赤い) without other Kanji.
    /// </summary>
    private static bool IsOkuriganaKunWord(string word, string kanjiChar)
    {
        if (string.IsNullOrWhiteSpace(word) || !word.StartsWith(kanjiChar, StringComparison.Ordinal) || word.Length <= kanjiChar.Length)
        {
            return false;
        }

        string tail = word[kanjiChar.Length..];
        bool hasHiragana = false;
        foreach (char c in tail)
        {
            if (c >= '\u4E00' && c <= '\u9FFF') return false; // contains another Kanji -> compound word, not okurigana
            if (c >= '\u3040' && c <= '\u309F') hasHiragana = true;
        }
        return hasHiragana;
    }

    /// <summary>
    /// Removes slash variants and dictionary okurigana dots (e.g. "あか.るい" -> "あかるい", "あした / みょうにち" -> "あした").
    /// </summary>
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
            if (!string.IsNullOrWhiteSpace(onKana))
            {
                parts.Add($"On: {onKana}");
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(onKana))
            {
                parts.Add($"On: {onKana}");
            }
            if (usage.SurfaceForm != item.Character)
            {
                parts.Add($"{usage.SurfaceForm} ({usage.Reading})");
            }
        }

        return string.Join("  •  ", parts);
    }

    private static KanjiLessonStepDto BuildWriteStep(KanjiItem item, CanonicalKanjiUsage usage, bool isRecall)
    {
        // Always speak and display the exact standalone Kana reading when practicing a single Kanji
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

    /// <summary>
    /// Builds a single-Kanji Hán Việt recognition step: displays only the single Kanji + its exact standalone reading,
    /// speaks that exact standalone reading, and expects the Sino-Vietnamese reading (Hán Việt) as the answer.
    /// </summary>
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

    /// <summary>
    /// Builds a compound On-yomi contrast question so learners experience both standalone Kun and multi-Kanji On readings.
    /// </summary>
    private static KanjiLessonStepDto? BuildLessonCompoundStep(
        KanjiItem item,
        CanonicalKanjiUsage primaryUsage,
        List<string> groupCompoundReadingPool,
        List<string> groupVocabMeaningPool,
        int choiceCount,
        Random rng)
    {
        var onReadings = item.Readings
            .Where(r => r.ReadingType.Equals("On", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Pick a multi-Kanji On compound that differs from the primary SurfaceForm (e.g., 朝食 for 朝, 昼食 for 昼, 説明 for 明)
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

            // Alternate between asking the On-yomi reading of the 2-Kanji compound and its Vietnamese meaning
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

        // Fallback to any remaining distinct vocabulary word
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
