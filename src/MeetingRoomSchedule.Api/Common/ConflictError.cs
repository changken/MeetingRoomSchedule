namespace MeetingRoomSchedule.Api.Common;

/// <summary>409 衝突錯誤，並在 ProblemDetails 的 extensions 附上造成衝突的資料。</summary>
public sealed record ConflictError : Error
{
    public ConflictError(string code, string description, string extensionKey, object extensionValue)
        : base(code, description, ErrorType.Conflict)
    {
        ExtensionKey = extensionKey;
        ExtensionValue = extensionValue;
    }

    public string ExtensionKey { get; }

    public object ExtensionValue { get; }
}
