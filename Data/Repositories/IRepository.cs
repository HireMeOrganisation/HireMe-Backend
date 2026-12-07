using System.Linq.Expressions;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Entities;

namespace HireMe.Data.Repositories;

[Repository]
public interface IRepository<T> where T : class, IRepositable
{
    /// <summary>
    /// Retrieves the first entity that matches the specified filter criteria.
    /// </summary>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entity.</param>
    /// <returns>The first entity that matches the filter criteria, or null if no such entity is found.</returns>
    ValueTask<T?> Get(Expression<Func<T, bool>> filter);

    /// <summary>
    /// Retrieves the first entity that matches the specified filter criteria and projects it to a different type.
    /// </summary>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entity.</param>
    /// <param name="selector">The selector expression used to project the entity to a different type.</param>
    /// <returns>The first projected entity that matches the filter criteria, or null if no such entity is found.</returns>
    ValueTask<T?> Get<TSelect>(Expression<Func<T, bool>> filter, Expression<Func<T, TSelect>> selector);

    /// <summary>
    /// Retrieves all entities that match the specified filter criteria.
    /// If no filter is provided, all entities are retrieved.
    /// </summary>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entities.</param>
    /// <returns>A list of entities that match the filter criteria.</returns>
    ValueTask<List<T>> All(Expression<Func<T, bool>>? filter = null);

    /// <summary>
    /// Retrieves all entities that match the specified filter criteria and projects them to a different type.
    /// If no filter is provided, all entities are retrieved.
    /// </summary>
    /// <param name="selector">The selector expression used to project the entities to a different type.</param>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entities.</param>
    /// <returns>A list of projected entities that match the filter criteria.</returns>
    ValueTask<List<TSelect>> All<TSelect>(Expression<Func<T, TSelect>> selector,
        Expression<Func<T, bool>>? filter = null);

    /// <summary>
    /// Checks if any entities match the specified filter criteria.
    /// </summary>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entities.</param>
    /// <returns>True if any entities match the filter criteria; otherwise, false.</returns>
    ValueTask<bool> Any(Expression<Func<T, bool>> filter);

    /// <summary>
    /// Counts the number of entities that match the specified filter criteria.
    /// </summary>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entities.</param>
    /// <returns>The number of entities that match the filter criteria.</returns>
    ValueTask<int> Count(Expression<Func<T, bool>> filter);

    /// <summary>
    /// Adds a new entity to the repository.
    /// </summary>
    /// <param name="entity">The entity to add.</param>
    /// <returns>The added entity.</returns>
    ValueTask<T> Add(T entity);

    /// <summary>
    /// Adds multiple entities to the repository.
    /// </summary>
    /// <param name="entities">The entities to add.</param>
    Task AddRange(IEnumerable<T> entities);

    /// <summary>
    /// Updates an existing entity in the repository.
    /// </summary>
    /// <param name="entity">The entity to update.</param>
    Task Update(T entity);

    /// <summary>
    /// Updates multiple entities in the repository.
    /// </summary>
    /// <param name="entities">The entities to update.</param>
    Task UpdateRange(IEnumerable<T> entities);

    /// <summary>
    /// Deletes an existing entity from the repository.
    /// </summary>
    /// <param name="entity">The entity to delete.</param>
    Task Delete(T entity);

    /// <summary>
    /// Deletes multiple entities from the repository.
    /// </summary>
    /// <param name="entities">The entities to delete.</param>
    Task DeleteRange(IEnumerable<T> entities);

    /// <summary>
    /// Deletes entities that match the specified filter criteria from the repository.
    /// </summary>
    /// <param name="filter">The filter expression used to specify the criteria for selecting the entities to delete.</param>
    Task DeleteWhere(Expression<Func<T, bool>> filter);
}