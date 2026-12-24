using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Integration.Tests.Conversations;

/// <summary>Counts the live connections the hosts are still busy with. The server ends one, and writes down when, a little
/// after the client has gone: a test waits for that, so that nothing of it is written into the database of the next.</summary>
public sealed class LiveRequests : IStartupFilter
{
    private readonly Lock gate = new();
    private int open;
    private TaskCompletionSource none = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WhenNoneAsync()
    {
        lock (gate)
        {
            return open == 0 ? Task.CompletedTask : none.Task;
        }
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, inner) =>
        {
            if (context.Request.Path != LiveClient.Url)
            {
                await inner(context);
                return;
            }

            lock (gate)
            {
                open++;
            }

            try
            {
                await inner(context);
            }
            finally
            {
                lock (gate)
                {
                    if (--open == 0)
                    {
                        none.SetResult();
                        none = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                }
            }
        });
        next(app);
    };
}
