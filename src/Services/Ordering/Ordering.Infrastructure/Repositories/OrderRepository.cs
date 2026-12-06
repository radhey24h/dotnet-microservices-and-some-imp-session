using Microsoft.EntityFrameworkCore;
using Ordering.Application.Contracts.Persistence;
using Ordering.Domain.Entities;
using Ordering.Infrastructure.Persistence;

namespace Ordering.Infrastructure.Repositories;

public class OrderRepository(OrderContext dbContext) : RepositoryBase<Order>(dbContext), IOrderRepository
{
    public async Task<IEnumerable<Order>> GetOrdersByUserName(string userName) =>
        await _dbContext.Orders
            .AsNoTracking()
            .Where(o => o.UserName == userName)
            .OrderByDescending(o => o.CreatedDate)
            .ToListAsync();
}
