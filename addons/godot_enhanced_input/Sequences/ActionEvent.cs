using Godot;

namespace GodotEnhancedInput;

// The script file an event effect had before 1.0.0-alpha.6 (ActionEvent.cs). A file that names that path without the
// script's uid (written at run time with no uid cache, or by hand) finds this script, so it still loads, as an event
// effect. Every action saved by 1.0.0-alpha.5 or older names this path (its Events list is typed with it, even when
// empty), so without it such an action, and every binding, context and configuration holding one, did not load.
// Not meant for new code: internal, and with no public constructor so the inspector does not offer it.
[Tool]
internal sealed partial class ActionEvent : ActionEventEffect
{
    private ActionEvent() { }
}
