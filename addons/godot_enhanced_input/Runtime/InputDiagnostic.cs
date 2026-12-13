using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// One problem the plugin found while running, as data: its stable <see cref="Code"/>, the call that hit it, and what
/// it was about. The same problem is also pushed to Godot's error log as text, ending with its code ("(GEI2001)").
/// Read them with <see cref="InputDiagnosticCodes.Reported"/>: the editor, a debugger panel, tests and other tools then
/// match codes instead of parsing messages.
/// </summary>
public sealed class InputDiagnostic
{
    internal InputDiagnostic(InputDiagnosticCode code, IssueSeverity severity, string method, string message, InputUser user, string action)
    {
        Code = code;
        Severity = severity;
        Method = method ?? string.Empty;
        Message = (message ?? string.Empty).ReplaceLineEndings(" ");   // one line: the log line ends with the code
        User = user;
        Action = action ?? string.Empty;
    }

    /// <summary>The stable code (<see cref="InputDiagnosticCode.UnknownAction"/>).</summary>
    public InputDiagnosticCode Code { get; }

    /// <summary>The code as tools show it ("GEI2001").</summary>
    public string CodeText => InputDiagnosticCodes.Text(Code);

    /// <summary>How serious it is: an error when the call did nothing.</summary>
    public IssueSeverity Severity { get; }

    /// <summary>The call that hit it, as the caller named it ("was_pressed", "PushContext").</summary>
    public string Method { get; }

    /// <summary>What is wrong, for people.</summary>
    public string Message { get; }

    /// <summary>The user the call was on, or null.</summary>
    public InputUser User { get; }

    /// <summary>The action (or context) the caller named, as it named it; empty when not about one.</summary>
    public string Action { get; }

    /// <summary>The log line: "method: message (GEI2001)".</summary>
    public override string ToString() => $"{Method}: {Message} ({CodeText})";
}

public static partial class InputDiagnosticCodes
{
    /// <summary>
    /// Raised on the thread that hit the problem (the main thread for script and gameplay calls), after it is logged.
    /// A handler that throws is ignored: reporting never changes what the call does. Unsubscribe when done; the event
    /// is static, so a subscription outlives scenes.
    /// </summary>
    public static event Action<InputDiagnostic> Reported;

    /// <summary>The code of a refused call's exception: closed for a disposed object, invalid argument for an argument, invalid state otherwise.</summary>
    internal static InputDiagnosticCode CodeOf(Exception e) => e switch
    {
        ObjectDisposedException => InputDiagnosticCode.Closed,
        ArgumentException => InputDiagnosticCode.InvalidArgument,
        _ => InputDiagnosticCode.InvalidState,
    };

    /// <summary>Logs an error with its code and raises <see cref="Reported"/>.</summary>
    internal static void Error(InputDiagnosticCode code, string method, string message, InputUser user = null, string action = null)
    {
        var diagnostic = new InputDiagnostic(code, IssueSeverity.Error, method, message, user, action);
        GD.PushError("[GodotEnhancedInput] " + diagnostic);
        if (Reported is not { } handlers) return;
        foreach (Action<InputDiagnostic> handler in handlers.GetInvocationList())
        {
            try { handler(diagnostic); }
            catch (Exception e) { GD.PushError($"[GodotEnhancedInput] a diagnostics handler threw: {e.Message}"); }
        }
    }
}
