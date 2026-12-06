using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Ordering.Application.Contracts.Persistence;
using Ordering.Domain.Common;
using Ordering.Infrastructure.Persistence;

namespace Ordering.Infrastructure.Repositories;

public class RepositoryBase<T>(OrderContext dbContext) : IAsyncRepository<T> where T : EntityBase
{
    protected readonly OrderContext _dbContext = dbContext;

    public async Task<IReadOnlyList<T>> GetAllAsync() =>
        await _dbContext.Set<T>().AsNoTracking().ToListAsync();

    public async Task<IReadOnlyList<T>> GetAsync(Expression<Func<T, bool>> predicate) =>
        await _dbContext.Set<T>().AsNoTracking().Where(predicate).ToListAsync();

    public virtual async Task<T?> GetByIdAsync(int id) =>
        await _dbContext.Set<T>().FindAsync(id);

    public async Task<T> AddAsync(T entity)
    {
        _dbContext.Set<T>().Add(entity);
        await _dbContext.SaveChangesAsync();
        return entity;
    }

    public async Task UpdateAsync(T entity)
    {
        _dbContext.Entry(entity).State = EntityState.Modified;
        await _dbContext.SaveChangesAsync();
    }

    public async Task DeleteAsync(T entity)
    {
        _dbContext.Set<T>().Remove(entity);
        await _dbContext.SaveChangesAsync();
    }
}
