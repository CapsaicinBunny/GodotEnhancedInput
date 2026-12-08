Both examples describe a condition for the context ID `vehicle`. They print
`vehicle active` without evaluating whether the context is currently active.

# [C#](#tab/csharp)

```csharp
var condition = new ContextCondition { ContextId = "vehicle" };
GD.Print(condition.Describe());
```

# [GDScript](#tab/gdscript)

```gdscript
const ContextConditionScript = preload("res://addons/godot_enhanced_input/Conditions/ContextCondition.cs")
var condition := ContextConditionScript.new()
condition.ContextId = "vehicle"
print(condition.Describe())
```

***
