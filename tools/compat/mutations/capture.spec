# Defects planted in the fixture capture itself (FixtureCapture.cs): each must be caught by FixtureCaptureCoverageTests
# or ReleasedCompatibilityTests. Same format as conditional-lists.spec; a path starting with / is from the repository root.
# id|list|defect|file|original|replacement
K-nofill|every exported list|lists left out while empty are not filled|/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs|        FillListsStoredWhenNotEmpty(obj);\n        return obj;|        return obj;
K-noscenario|stage lists|the stage_lists scenario is not captured|/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs|        yield return ("stage_lists", StageLists());\n|
K-palindrome|EnhancedInputAction.Triggers|the action's triggers are a palindrome (a reversed list looks the same)|/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs|aim.Triggers = new() { hold, pressed, hold, pressed };|aim.Triggers = new() { hold, pressed, pressed, hold };
K-noshare|ActionBinding.Triggers|the binding's hold trigger is a copy, not the action's|/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs|first.Triggers = new() { guard, hold };|first.Triggers = new() { guard, new HoldTrigger { HoldSeconds = 0.4f, OneShot = true } };
K-nosharedfile|shared objects|the shared-object record is not written|/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs|name + ".shared.txt"), string.Join|name + ".shared.off"), string.Join
K-sharedcount|shared objects|an object reached twice is not recorded as shared|/GodotEnhancedInput.Tests/Compatibility/FixtureCapture.cs|if (paths[obj].Count > 1) lines.Add|if (paths[obj].Count > 2) lines.Add
