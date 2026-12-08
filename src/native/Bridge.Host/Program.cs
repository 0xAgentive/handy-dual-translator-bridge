using System.IO.Pipes;
using System.Text.Json.Nodes;
using HandyLocalChromeTranslatorBridge.Core;

namespace HandyLocalChromeTranslatorBridge.Host;

internal static class Program
{
    private static Task<int> Main(string[] args) =>
        args.Length > 0 && string.Equals(args[0], "handy-config", StringComparison.Ordinal)
            ? HandyConfigCommand.RunAsync(args[1..])
            : NativeMessagingRelay.RunAsync(args);
}

public static class NativeMessagingRelay
{
    public static async Task<int> RunAsync(string[] args)
    {
        var origin = args.FirstOrDefault(arg => arg.StartsWith("chrome-extension://", StringComparison.Ordinal))
                     ?? "";
        if (!string.Equals(origin, BridgeConstants.ExtensionOrigin, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Native Messaging origin rejected.");
            return 2;
        }

        NativePipeDiscoveryRecord discovery;
        try
        {
            discovery = NativePipeDiscovery.Read(Paths.GetDefault().NativeDiscoveryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BridgeException)
        {
            Console.Error.WriteLine("Bridge session discovery is unavailable.");
            return 3;
        }

        await using var stdin = Console.OpenStandardInput();
        await using var stdout = Console.OpenStandardOutput();
        using var pipe = new NamedPipeClientStream(
            ".",
            discovery.PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(3000).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine("Bridge tray process is not accepting Native Messaging connections.");
            return 4;
        }

        await NativeFraming.WriteEnvelopeAsync(pipe, ProtocolEnvelope.Create("hello", new JsonObject
        {
            ["application_version"] = BridgeConstants.ProductVersion,
            ["protocol_version"] = BridgeConstants.ProtocolVersion,
            ["origin"] = origin,
            ["process_id"] = Environment.ProcessId,
            ["challenge"] = discovery.Challenge,
            ["build_id"] = BridgeConstants.ProductVersion,
            ["features"] = new JsonArray("stdio-native-messaging", "named-pipe-relay")
        }), CancellationToken.None).ConfigureAwait(false);

        using var stop = new CancellationTokenSource();
        var browserToPipe = RelayAsync(stdin, pipe, stop.Token);
        var pipeToBrowser = RelayAsync(pipe, stdout, stop.Token);
        var finished = await Task.WhenAny(browserToPipe, pipeToBrowser).ConfigureAwait(false);
        stop.Cancel();
        try
        {
            await finished.ConfigureAwait(false);
        }
        catch (BridgeException exception)
        {
            Console.Error.WriteLine(exception.ErrorCode);
            return 5;
        }
        return 0;
    }

    private static async Task RelayAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var envelope = await NativeFraming.ReadEnvelopeAsync(input, cancellationToken).ConfigureAwait(false);
            if (envelope is null)
            {
                return;
            }
            await NativeFraming.WriteEnvelopeAsync(output, envelope, cancellationToken).ConfigureAwait(false);
        }
    }
}
