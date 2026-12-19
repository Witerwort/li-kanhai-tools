namespace LiKanhaiTools;

internal enum GameCapability { Settings, Broadcast, Capture, Map, Relationships, Officer }

internal sealed record SessionKey(int ProcessId, string Battle, string Target)
{
    public bool Valid(GameCapability capability) =>
        !string.IsNullOrWhiteSpace(Target) && (capability is GameCapability.Settings or GameCapability.Map or GameCapability.Capture or GameCapability.Relationships ||
            ProcessId > 0 && !string.IsNullOrWhiteSpace(Battle));
}

internal sealed record CapabilityCheck(GameCapability Capability, bool Supported, string Reason)
{
    public static CapabilityCheck FromIssue(GameCapability capability, string? issue) =>
        new(capability, issue is null, issue ?? "");
    public string? Issue => Supported ? null : Reason;
}
