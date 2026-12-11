namespace GodotEnhancedInput;

// A project's own trigger declared in the plugin's namespace (ContextTests.EveryBuiltInStage_IsMarked_AndNothingElseCounts):
// the namespace does not make it a built-in.
public partial class ProjectTriggerInPluginNamespace : InputTrigger
{
    protected override TriggerPhase Update(in TriggerContext context, bool actuated, bool wasActuated) => TriggerPhase.Idle;
}
