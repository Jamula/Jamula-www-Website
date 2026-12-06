namespace JamulaAccelerator.Api;

public static class Program
{
    public static Task<int> Main(string[] args) => RunMainAsync(args);

    public static async Task<int> RunMainAsync(
        string[] args,
        AcceleratorHostDependencies? dependencies = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length >= 1 && string.Equals(args[0], "--validate-config", StringComparison.Ordinal))
        {
            await using var validated = AcceleratorApiHost.BuildApp(args[1..], dependencies);
            return 0;
        }

        await using var app = AcceleratorApiHost.BuildApp(args, dependencies);
        await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
        await app.WaitForShutdownAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }
}
