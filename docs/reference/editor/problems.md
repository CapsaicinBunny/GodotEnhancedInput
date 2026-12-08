# Problems

Open Problems to inspect configuration issues. The tab title includes the count of errors and warnings. Select issues to identify the action, mapping, or resource involved and open it for editing.

1. Start with errors that prevent a resource from working, such as a missing action, invalid reference, or sequence with no step to wait for.
2. Review warnings in the context of your design. For example, overlaps can be intentional, and an event condition configured without any event never holds.
3. Return to the problem list after edits and check whether the reported issue is gone. For layout-specific issues, inspect the effective binding in the matching layout.

The validation API can run over the same mapping contexts in automated tests. See [validation](../../recording-and-tools.md#validation).

![Problems workspace listing validation warnings](../../assets/editor/workspace-problems.png)

## API reference

- [BindingValidator](xref:GodotEnhancedInput.BindingValidator)
- [BindingIssue](xref:GodotEnhancedInput.BindingIssue)
- [IssueSeverity](xref:GodotEnhancedInput.IssueSeverity)
