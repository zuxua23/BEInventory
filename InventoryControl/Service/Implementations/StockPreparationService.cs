namespace InventoryControl.Service.Implementations;

using InventoryControl.Database;
using InventoryControl.DTO;
using InventoryControl.Entity;
using InventoryControl.Models;
using InventoryControl.Service.Interfaces;
using InventoryControl.Utility;
using Microsoft.EntityFrameworkCore;

public class StockPreparationService : IStockPreparationService
{
    private readonly AppDBContext _db;

    public StockPreparationService(AppDBContext db)
    {
        _db = db;
    }

    public async Task PrepareAsync(
        StockPreparationRequestDto dto,
        string user
    )
    {
        using var trx = await _db.Database.BeginTransactionAsync();

        try
        {
            var now = DateTime.UtcNow;

            DailyFileLogger.Info(
                $"Starting stock preparation process. DO='{dto.DoId}', ScannerType='{dto.ScannerType}', Code='{dto.Code}'.",
                user
            );

            var doData = await _db.DOs
                .Include(d => d.Details)
                .FirstOrDefaultAsync(d =>
                    d.DoId == dto.DoId &&
                    !d.IsDelete
                );

            if (doData == null)
            {
                DailyFileLogger.Warn(
                    $"Delivery order '{dto.DoId}' was not found.",
                    user
                );

                throw new Exception("Delivery order not found.");
            }

            if (doData.Status == DoStatus.COMPLETED)
                throw new Exception("Completed delivery order cannot be prepared.");

            var location = await _db.Locations
                .FirstOrDefaultAsync(x =>
                    x.Id == dto.LocId &&
                    !x.IsDelete
                );

            if (location == null)
            {
                DailyFileLogger.Warn(
                    $"Location with ID '{dto.LocId}' was not found.",
                    user
                );

                throw new Exception( "Location not found." );
            }

            Tag? tag;

            if (dto.ScannerType == "RFID")
            {
                tag = await _db.Tags
                    .FirstOrDefaultAsync(t =>
                        t.EpcTag == dto.Code && !t.IsDelete
                    );

                DailyFileLogger.Info(
                    $"RFID scanner detected code '{dto.Code}'.",
                    user
                );
            }
            else
            {
                tag = await _db.Tags
                    .FirstOrDefaultAsync(t =>
                        t.TagId == dto.Code && !t.IsDelete
                    );

                DailyFileLogger.Info(
                    $"QR scanner detected code '{dto.Code}'.",
                    user
                );
            }

            if (tag == null)
            {
                DailyFileLogger.Warn(
                    $"Tag with code '{dto.Code}' was not found.",
                    user
                );

                throw new Exception("Tag not found.");
            }

            if (tag.Status != TagStatus.IN_STOCK)
            {
                DailyFileLogger.Warn(
                    $"Tag '{tag.TagId}' is not in stock in status. Current status='{tag.Status}'.",
                    user
                );

                throw new Exception(
                    $"Tag '{tag.TagId}' is not in stock in status."
                );
            }

            var detail = doData.Details
                    .FirstOrDefault(d => d.ItemId == tag.ItemId);

            if (detail == null)
            {
                DailyFileLogger.Warn(
                    $"Item '{tag.ItemId}' does not exist in DO '{dto.DoId}'.",
                    user
                );

                throw new Exception(
                    "Item does not exist in delivery order."
                );
            }

            var tagAlreadyLinked = await _db.DODetailTags
          .AnyAsync(x => x.TagId == tag.Id);

            if (tagAlreadyLinked)
                throw new Exception($"Tag '{tag.TagId}' already linked to delivery order detail.");

            var preparedCount = await _db.DODetailTags
                .CountAsync(x =>
                    x.DoDetailId == detail.DoDetailId
                );

            if (preparedCount >= detail.QtyRequired)
            {
                DailyFileLogger.Warn(
                    $"Required quantity already fulfilled for ItemId '{tag.ItemId}' in DO '{dto.DoId}'.",
                    user
                );

                throw new Exception(
                    "Required quantity already fulfilled for this item."
                );
            }

            //var reservedCount =
            //    await _db.TransactionDetails
            //        .Where(td =>
            //            td.ItemId == tag.ItemId &&
            //            td.Transaction.TrsType ==
            //                TransactionType.STOCK_PREPARATION &&
            //            td.Transaction.ReferenceId ==
            //                dto.DoId
            //        )
            //        .CountAsync();


            var transaction = new Transaction
            {
                TrsId = Guid.NewGuid().ToString(),
                TrsType = TransactionType.STOCK_PREPARATION,
                ReferenceId = dto.DoId,
                CreatedBy = user,
                CreatedAt = now
            };

            _db.Transactions.Add(transaction);

            _db.TransactionDetails.Add(
                new Transaction_Detail
                {
                    TrdId = Guid.NewGuid().ToString(),
                    TrsId = transaction.TrsId,
                    TagId = tag.Id,
                    ItemId = tag.ItemId
                }
            );

            _db.DODetailTags.Add(
                new DODetailTag
                {
                    Id = Guid.NewGuid().ToString(),
                    DoDetailId = detail.DoDetailId,
                    TagId = tag.Id,
                    CreatedAt = now
                }
            );

            tag.Status = TagStatus.RESERVED;
            tag.LocationId = location.Id;
            tag.UpdatedBy = user;
            tag.UpdatedAt = now;

            _db.Histories.Add(
                new HistoryPrint
                {
                    Id = Guid.NewGuid().ToString(),
                    TagId = tag.Id,
                    ItemId = tag.ItemId,
                    Type = HistoryType.STOCK_PREPARATION,
                    Reference = dto.DoId,
                    Action = "RESERVED_TO_" +
                    location.Name.Replace(" ", "_").ToUpper(),
                    CreatedBy = user,
                    CreatedAt = now
                }
            );


            if (doData.Status == DoStatus.DRAFT)
            {
                doData.Status = DoStatus.PREPARATION;
                doData.UpdatedBy = user;
                doData.UpdatedAt = now;

                DailyFileLogger.Info(
                    $"Delivery order '{dto.DoId}' status updated from DRAFT to PREPARATION.",
                    user
                );

            }

            await _db.SaveChangesAsync();

            await trx.CommitAsync();

            DailyFileLogger.Info(
                $"Stock preparation completed successfully. DO='{dto.DoId}', Tag='{tag.TagId}', TransactionId='{transaction.TrsId}'.",
                user
            );

            DailyFileLogger.Audit(
                action: "STOCK_PREPARATION",
                entity: "TAG",
                entityId: tag.TagId,
                performedBy: user,
                description:
                    $"Reserved tag '{tag.TagId}' for DO '{dto.DoId}' at location '{location.Name}'."
            );
        }
        catch (Exception ex)
        {
            await trx.RollbackAsync();

            DailyFileLogger.Error(
                "An error occurred during stock preparation process.",
                ex,
                user
            );

            throw;
        }
    }

    public async Task PrepareBulkAsync(StockPreparationBulkRequestDto dto, string user)
    {
        using var trx = await _db.Database.BeginTransactionAsync();
        try
        {
            var now = DateTime.UtcNow;

            if (dto.ScannedCodes == null || !dto.ScannedCodes.Any())
                throw new Exception("No tags provided");

            var scannedCodes = dto.ScannedCodes
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct()
                .ToList();

            if (!scannedCodes.Any())
                throw new Exception("No valid tags provided.");


            DailyFileLogger.Info($"PrepareBulk started. DO: {dto.DoId}, Total: {dto.ScannedCodes.Count}, Scanner: {dto.ScannerType}");

            var doData = await _db.DOs
                .Include(d => d.Details)
                .FirstOrDefaultAsync(d => d.DoId == dto.DoId && !d.IsDelete);

            if (doData == null)
                throw new Exception("DO not found");

            if (doData.Status == DoStatus.COMPLETED)
                throw new Exception("Completed delivery order cannot be prepared.");

            var location = await _db.Locations
                .FirstOrDefaultAsync(x => x.Id == dto.LocId && !x.IsDelete);

            if (location == null)
                throw new Exception("Location not found");

            var tags = dto.ScannerType == "RFID"
                ? await _db.Tags.Where(t => scannedCodes.Contains(t.EpcTag) && !t.IsDelete).ToListAsync()
                : await _db.Tags.Where(t => scannedCodes.Contains(t.TagId) && !t.IsDelete).ToListAsync();

            if (!tags.Any())
                throw new Exception("Tags not found in database");

            var foundCodes = dto.ScannerType == "RFID"
                ? tags.Select(t => t.EpcTag).ToHashSet()
                : tags.Select(t => t.TagId).ToHashSet();

            var missing = dto.ScannedCodes.Where(c => !foundCodes.Contains(c)).ToList();

            if (missing.Any())
                throw new Exception($"Tags not found: {string.Join(", ", missing)}");

            foreach (var tag in tags)
            {
                if (tag.Status != TagStatus.IN_STOCK)
                    throw new Exception($"Tag {tag.TagId} status is {tag.Status}, must be Stock IN");

                var detail = doData.Details
                    .FirstOrDefault(d => d.ItemId == tag.ItemId);

                if (detail == null)
                    throw new Exception($"Item {tag.ItemId} is not in this DO");
            }

            var tagIds = tags.Select(t => t.Id).ToList();

            var alreadyLinkedTags = await _db.DODetailTags
                .Where(x => tagIds.Contains(x.TagId))
                .Select(x => x.TagId)
                .ToListAsync();

            if (alreadyLinkedTags.Any())
                throw new Exception("One or more scanned tags already linked to delivery order detail.");

            var preparedPerDetail = await _db.DODetailTags
                .Where(x =>
                    doData.Details.Select(d => d.DoDetailId).Contains(x.DoDetailId)
                )
                .GroupBy(x => x.DoDetailId)
                .Select(g => new
                {
                    DoDetailId = g.Key,
                    Count = g.Count()
                })
                .ToDictionaryAsync(x => x.DoDetailId, x => x.Count);

            var newCountPerItem = tags.GroupBy(t => t.ItemId)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var kv in newCountPerItem)
            {
                var detail = doData.Details.First(d => d.ItemId == kv.Key);

                var alreadyPrepared = preparedPerDetail.ContainsKey(detail.DoDetailId)
                    ? preparedPerDetail[detail.DoDetailId]
                    : 0;

                var totalAfter = alreadyPrepared + kv.Value;

                if (totalAfter > detail.QtyRequired)
                {
                    throw new Exception(
                        $"Item {kv.Key} quantity exceeds requirement. Scanned: {kv.Value}, already prepared: {alreadyPrepared}, required: {detail.QtyRequired}."
                    );
                }
            }

            var transaction = new Transaction
            {
                TrsId = Guid.NewGuid().ToString(),
                TrsType = TransactionType.STOCK_PREPARATION,
                ReferenceId = dto.DoId,
                CreatedBy = user,
                CreatedAt = now
            };
            _db.Transactions.Add(transaction);

            foreach (var tag in tags)
            {
                var detail = doData.Details
                    .First(d => d.ItemId == tag.ItemId);

                _db.TransactionDetails.Add(
                    new Transaction_Detail
                    {
                        TrdId = Guid.NewGuid().ToString(),
                        TrsId = transaction.TrsId,
                        TagId = tag.Id,
                        ItemId = tag.ItemId
                    }
                );

                _db.DODetailTags.Add(
                    new DODetailTag
                    {
                        Id = Guid.NewGuid().ToString(),
                        DoDetailId = detail.DoDetailId,
                        TagId = tag.Id,
                        CreatedAt = now
                    }
                );

                tag.Status = TagStatus.RESERVED;
                tag.LocationId = location.Id;
                tag.UpdatedBy = user;
                tag.UpdatedAt = now;

                _db.Histories.Add(
                    new HistoryPrint
                    {
                        Id = Guid.NewGuid().ToString(),
                        TagId = tag.Id,
                        ItemId = tag.ItemId,
                        Type = HistoryType.STOCK_PREPARATION,
                        Reference = dto.DoId,
                        Action = "RESERVED_TO_" +
                            location.Name.Replace(" ", "_").ToUpper(),
                        CreatedBy = user,
                        CreatedAt = now
                    }
                );
            }

            if (doData.Status == DoStatus.DRAFT)
            {
                doData.Status = DoStatus.PREPARATION;
                doData.UpdatedBy = user;
                doData.UpdatedAt = now;
            }

            await _db.SaveChangesAsync();
            await trx.CommitAsync();

            DailyFileLogger.Info($"PrepareBulk successful. DO: {dto.DoId}, Total reserved: {tags.Count}, Trx: {transaction.TrsId}");
        }
        catch (Exception ex)
        {
            await trx.RollbackAsync();
            DailyFileLogger.Error("Error in PrepareBulkAsync", ex);
            throw;
        }
    }

    public async Task<List<DOResponseDto>> GetDoDraftAsync()
    {
        try
        {
            var result = await _db.DOs
            .Include(x => x.Details)
            .ThenInclude(d => d.Item)
            .Where(x => !x.IsDelete &&
                (x.Status == DoStatus.DRAFT))
            .Select(x => new DOResponseDto
            {
                DoId = x.DoId,
                DoNumber = x.DoNumber,
                ScannerType = x.ScannerType,
                Status = x.Status.ToString(),
                CreatedAt = x.CreatedAt,
                Details = x.Details.Select(d => new DODetailResponseDto
                {
                    DoDetailId = d.DoDetailId,
                    ItemId = d.ItemId,
                    ItemName = d.Item.Name,
                    QtyRequired = d.QtyRequired
                }).ToList()
            })
            .ToListAsync();

            DailyFileLogger.Info($"Successfully retrieved DO data, total: {result.Count}");
            return result;
        }
        catch (Exception ex)
        {
            DailyFileLogger.Error("Failed to retrieve DO data", ex);
            throw;
        }
    }

    public async Task<DOResponseDto?> GetDoDetailAsync(string id)
    {
        return await _db.DOs
            .Include(x => x.Details)
            .ThenInclude(d => d.Item)
            .Where(x => x.DoId == id && !x.IsDelete)
            .Select(x => new DOResponseDto
            {
                DoId = x.DoId,
                DoNumber = x.DoNumber,
                ScannerType = x.ScannerType,
                Status = x.Status.ToString(),
                CreatedAt = x.CreatedAt,
                Details = x.Details.Select(d => new DODetailResponseDto
                {
                    DoDetailId = d.DoDetailId,
                    ItemId = d.ItemId,
                    ItemName = d.Item.Name,
                    QtyRequired = d.QtyRequired
                }).ToList()
            })
            .FirstOrDefaultAsync();
    }

    public async Task<object> GetTagsInfoBulkAsync(TagBulkInfoRequestDto dto)
    {
        var isRfid = dto.ScannerType == "RFID";
        var query = _db.Tags
            .Include(t => t.Item)
            .Include(t => t.Location)
            .AsQueryable();

        var codes = dto.Codes;
        if (isRfid)
        {
            query = query.Where(t => EF.Constant(codes).Contains(t.EpcTag));
        }
        else
        {
            query = query.Where(t => EF.Constant(codes).Contains(t.TagId));
        }

        var tags = await query.Select(t => new
        {
            TagId = t.TagId,
            EpcTag = t.EpcTag,
            ItemId = t.ItemId,
            ItemName = t.Item != null ? t.Item.Name : null,
            Status = t.Status == TagStatus.IN_STOCK ? "IN_STOCK" : null,
            Location = t.Location != null ? t.Location.Name : null
        }).ToListAsync();

        return tags;
    }

    public async Task<List<AvailableTagDto>> GetAvailableTagsForDoAsync(string doId)
    {
        var doData = await _db.DOs
            .Include(d => d.Details)
            .FirstOrDefaultAsync(d => d.DoId == doId && !d.IsDelete);

        if (doData == null)
            throw new Exception($"Delivery order '{doId}' not found.");

        if (doData.Details == null || !doData.Details.Any())
            return new List<AvailableTagDto>();

        var itemIds = doData.Details.Select(d => d.ItemId).ToList();

        var tags = await _db.Tags
            .Include(t => t.Item)
            .Where(t =>
                EF.Constant(itemIds).Contains(t.ItemId) &&
                t.Status == TagStatus.IN_STOCK &&
                !t.IsDelete)
            .Select(t => new AvailableTagDto
            {
                EpcTag = t.EpcTag,
                TagId = t.TagId,
                ItemId = t.ItemId,
                ItemName = t.Item != null ? t.Item.Name : null,
                Status = t.Status.ToString()
            })
            .ToListAsync();

        DailyFileLogger.Info(
            $"Pre-fetch available tags for DO '{doId}': {tags.Count} IN_STOCK tags found for {itemIds.Count} items."
        );

        return tags;
    }
}