namespace InventoryControl.Service.Implementations;

using InventoryControl.Database;
using InventoryControl.DTO;
using InventoryControl.Service.Interfaces;
using Microsoft.EntityFrameworkCore;

public class LogService : ILogService
{
    private readonly AppDBContext _db;

    public LogService(AppDBContext db)
    {
        _db = db;
    }
    private readonly string _auditPath =
        Path.Combine(
            Directory.GetCurrentDirectory(),
            "Logs",
            "Audit"
        );

    public async Task<List<ActivityLogDto>>
        GetRecentActivitiesAsync(int take = 10)
    {
        var date =
            DateTime.Now.ToString("yyyy-MM-dd");

        var filePath =
            Path.Combine(
                _auditPath,
                $"audit-{date}.log"
            );

        if (!File.Exists(filePath))
        {
            return new List<ActivityLogDto>();
        }

        var lines = File.ReadLines(filePath)
            .Reverse()
            .Take(take)
            .ToList();

        var result =
            new List<ActivityLogDto>();

        foreach (var line in lines)
        {
            try
            {
                var dto = new ActivityLogDto();

                var rawTime = line.Substring(0, 23);

                dto.Time = DateTime.Parse(rawTime).ToString("HH:mm:ss");

                dto.Action =   Extract(line, "Action='", "'");

                dto.Entity = Extract(line, "Entity='", "'");

                dto.EntityId = Extract(line, "EntityId='", "'");

                dto.UserId = Extract(line, "PerformedBy='", "'");

                dto.User = dto.UserId;

                dto.Description = ExtractToEnd(line, "Description='");

                result.Add(dto);
            }
            catch
            {
                // ignore broken line
            }
        }
        var userIds = result
                 .Select(x => x.UserId)
                 .Where(x => !string.IsNullOrWhiteSpace(x) && x != "-")
                 .Distinct()
                 .ToList();

        if (userIds.Count == 0)
        {
            return result;
        }

        var users = await _db.Users
            .AsNoTracking()
            .Where(x => userIds.Contains(x.UserId))
            .Select(x => new
            {
                x.UserId,
                x.Fullname
            })
            .ToDictionaryAsync(
                x => x.UserId,
                x => x.Fullname
            );

        foreach (var item in result)
        {
            if (users.TryGetValue(item.UserId, out var fullName))
            {
                item.User =
                    string.IsNullOrWhiteSpace(fullName)
                        ? item.UserId
                        : fullName;
            }
        }

        return result;
    }


    private string Extract(
        string source,
        string start,
        string end
    )
    {
        var startIndex =
            source.IndexOf(start);

        if (startIndex == -1)
        {
            return "-";
        }

        startIndex += start.Length;

        var endIndex =
            source.IndexOf(
                end,
                startIndex
            );

        if (endIndex == -1)
        {
            return "-";
        }

        return source.Substring(
            startIndex,
            endIndex - startIndex
        );
    }

    private string ExtractToEnd(
        string source,
        string start
    )
    {
        var startIndex =
            source.IndexOf(start);

        if (startIndex == -1)
        {
            return "-";
        }

        startIndex += start.Length;

        var value = source
            .Substring(startIndex)
            .TrimEnd();

        if (value.EndsWith("'"))
        {
            value = value
                .Substring(0, value.Length - 1);
        }

        return string.IsNullOrWhiteSpace(value)
            ? "-"
            : value;
    }
}