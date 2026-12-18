using System.Collections.Immutable;

namespace SurveyX.Toolkit.Contracts;

public enum CliAction { Detect, Install, Uninstall, AutoUpdate, Startup, AppCode }
public enum CliParseState { NotCommand, Valid, Invalid }

/// <summary>Parsed legacy command only. File paths are opaque text, not permission to access files.</summary>
public sealed class CliInvocation(CliAction action, string? target, string? feedFile, string? resultFile,
    ImmutableArray<string> ask)
{
    public CliAction Action { get; } = action;
    public string? Target { get; } = target;
    public string? FeedFile { get; } = feedFile;
    public string? ResultFile { get; } = resultFile;
    public ImmutableArray<string> Ask { get; } = ask;
}

public sealed record CliParseResult(CliParseState State, CliInvocation? Invocation = null);
