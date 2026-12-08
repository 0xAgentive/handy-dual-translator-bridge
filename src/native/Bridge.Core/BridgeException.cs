namespace HandyLocalChromeTranslatorBridge.Core;

public sealed class BridgeException : Exception
{
    public string ErrorCode { get; }

    public BridgeException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public BridgeException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }
}
