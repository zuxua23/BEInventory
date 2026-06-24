using InventoryControl.DTO;

namespace InventoryControl.Service.Interfaces;

public interface ILogService
{
    Task<List<ActivityLogDto>> GetRecentActivitiesAsync(int take = 10);
}