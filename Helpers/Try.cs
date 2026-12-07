namespace HireMe.Helpers;

/// <summary>
/// Provides helper methods to execute delegates safely and capture success state
/// with an error message instead of propagating exceptions.
/// </summary>
public abstract class Try
{
    /// <summary>
    /// Executes a synchronous action and captures any thrown exception.
    /// </summary>
    /// <param name="action">The action to execute.</param>
    /// <returns>
    /// A tuple containing:
    /// <list type="bullet">
    /// <item><description><c>Success</c>: <see langword="true"/> if execution completed without exception; otherwise <see langword="false"/>.</description></item>
    /// <item><description><c>ErrorMessage</c>: An empty string on success; otherwise the exception message.</description></item>
    /// </list>
    /// </returns>
    public static (bool Success, string ErrorMessage) Invoke(Action? action)
    {
        try
        {
            if (action == null)
                return (false, "Action is null.");

            action();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Executes an asynchronous action and captures any thrown exception.
    /// </summary>
    /// <param name="action">The asynchronous action to execute.</param>
    /// <returns>
    /// A task that resolves to a tuple containing:
    /// <list type="bullet">
    /// <item><description><c>Success</c>: <see langword="true"/> if execution completed without exception; otherwise <see langword="false"/>.</description></item>
    /// <item><description><c>ErrorMessage</c>: An empty string on success; otherwise the exception message.</description></item>
    /// </list>
    /// </returns>
    public static async Task<(bool Success, string ErrorMessage)> Invoke(Func<Task>? action)
    {
        try
        {
            if (action == null)
                return (false, "Action is null.");

            await action();
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}