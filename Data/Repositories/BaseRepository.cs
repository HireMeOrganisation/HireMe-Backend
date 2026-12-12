using System.Linq.Expressions;
using DIAutowire.Attributes.Implementation;
using HireMe.Data.Context;
using HireMe.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HireMe.Data.Repositories;

///<inheritdoc cref="IRepository{TEntity}"/>
[Autowire]
public class BaseRepository<TEntity> : IRepository<TEntity> where TEntity : class, IRepositable
{
    private readonly IAppDbContext _context;

    public BaseRepository(IAppDbContext context)
    {
        _context = context;
    }

    public async ValueTask<TEntity?> Get(Expression<Func<TEntity, bool>> filter) =>
        await _context.Context.Set<TEntity>().AsNoTracking().FirstOrDefaultAsync(filter);

    public async ValueTask<TEntity?> Get<TSelect>(Expression<Func<TEntity, bool>> filter,
        Expression<Func<TEntity, TSelect>> selector) =>
        await _context.Context.Set<TEntity>().AsNoTracking().Where(filter).Select(selector)
            .FirstOrDefaultAsync() as TEntity;

    public async ValueTask<List<TEntity>> All(Expression<Func<TEntity, bool>>? filter = null) =>
        filter is null
            ? await _context.Context.Set<TEntity>().AsNoTracking().ToListAsync()
            : await _context.Context.Set<TEntity>().AsNoTracking().Where(filter).ToListAsync();

    public async ValueTask<List<TSelect>> All<TSelect>(Expression<Func<TEntity, TSelect>> selector,
        Expression<Func<TEntity, bool>>? filter = null) => filter is null
        ? await _context.Context.Set<TEntity>().AsNoTracking().Select(selector).ToListAsync()
        : await _context.Context.Set<TEntity>().AsNoTracking().Where(filter).Select(selector).ToListAsync();

    public async ValueTask<bool> Any(Expression<Func<TEntity, bool>> filter) =>
        await _context.Context.Set<TEntity>().AsNoTracking().AnyAsync(filter);

    public async ValueTask<int> Count(Expression<Func<TEntity, bool>> filter) =>
        await _context.Context.Set<TEntity>().AsNoTracking().CountAsync(filter);

    public async ValueTask<TEntity> Add(TEntity entity)
    {
        await _context.Context.Set<TEntity>().AddAsync(entity);
        await _context.Context.SaveChangesAsync();
        _context.Context.ChangeTracker.Clear();
        return entity;
    }

    public async Task AddRange(IEnumerable<TEntity> entities)
    {
        await _context.Context.Set<TEntity>().AddRangeAsync(entities);
        await _context.Context.SaveChangesAsync();
        _context.Context.ChangeTracker.Clear();
    }

    public async Task Update(TEntity entity)
    {
        _context.Context.Set<TEntity>().Update(entity);
        await _context.Context.SaveChangesAsync();
        _context.Context.ChangeTracker.Clear();
    }

    public async Task UpdateRange(IEnumerable<TEntity> entities)
    {
        _context.Context.Set<TEntity>().UpdateRange(entities);
        await _context.Context.SaveChangesAsync();
        _context.Context.ChangeTracker.Clear();
    }

    public async Task Delete(TEntity entity)
    {
        _context.Context.Set<TEntity>().Remove(entity);
        await _context.Context.SaveChangesAsync();
        _context.Context.ChangeTracker.Clear();
    }

    public async Task DeleteRange(IEnumerable<TEntity> entities)
    {
        _context.Context.Set<TEntity>().RemoveRange(entities);
        await _context.Context.SaveChangesAsync();
        _context.Context.ChangeTracker.Clear();
    }

    public async Task DeleteWhere(Expression<Func<TEntity, bool>> filter)
    {
        await _context.Context.Set<TEntity>().Where(filter).ExecuteDeleteAsync();
        _context.Context.ChangeTracker.Clear();
    }
}