using System.IO.Pipes;
using System.Text;

namespace VectorAnimationEngine;

// Shared by the native file association and the source launcher.
internal static partial class InstanceActivation
{
    private const string PipeName = "Vector2DAnimationEngine.Native.Activation";
    private const int ConnectTimeoutMilliseconds = 2000;
    private const int MaxPathBytes = 32 * 1024;

    internal static void SendProjectPath(string projectPath)
    {
        var payload = Encoding.UTF8.GetBytes(projectPath);
        if (payload.Length > MaxPathBytes) throw new PathTooLongException();
        using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
        client.Connect(ConnectTimeoutMilliseconds);
        client.Write(BitConverter.GetBytes(payload.Length));
        client.Write(payload);
        client.Flush();
    }
}
