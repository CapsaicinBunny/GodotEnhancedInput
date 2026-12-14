using System;

namespace GodotEnhancedInput;

/// <summary>
/// The shared script-call contract of a type whose generated script bindings are guarded (tools/BindingGenerator, D7):
/// a caller error the C# member throws (<see cref="UserChanges.IsCallerError"/>: an <see cref="ArgumentException"/> or
/// <see cref="InvalidOperationException"/>, a closed user's change among them) is reported through
/// <see cref="ScriptRefused"/> and answered with the binding's neutral value (false, 0, null), never thrown into the
/// script. Any other exception is not caught. A void member marked [UserChange] answers whether it ran.
/// </summary>
internal interface IScriptCalls
{
    /// <summary>
    /// Reports a refused script call as this type's errors read ("[GodotEnhancedInput] settings.set_flag: …") and answers
    /// true; or answers false to let the exception through, as for every other caller (a disposed feature handle throws on
    /// every member, its script forms included).
    /// </summary>
    bool ScriptRefused(string method, Exception error);
}
