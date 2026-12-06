#if TOOLS
using System;
using System.Linq;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// The Problems workspace: what <see cref="BindingValidator"/> finds, filtered by severity; counts; and the issue
/// details, with a jump to the mapping and a way to mark an issue as intentional (kept in the mapping context, or for
/// an action's own issue in the action, so it travels with the project).
/// </summary>
public partial class EnhancedInputDock
{
    private enum ProblemFilter { All, Errors, Warnings, Info, Intentional }

    private ProblemFilter _problemFilter = ProblemFilter.All;
    private Tree _problems;
    private Button[] _problemFilters;
    private Label _errorStat, _warningStat, _checkedStat, _issueTitle, _issueMessage;
    private GridContainer _issueFacts;
    private Button _goToIssue, _markIssue;
    private VBoxContainer _issueDetails;
    private BindingIssue _selectedIssue;

    private Control BuildProblemsWorkspace()
    {
        var page = _ui.Column(0);
        page.Name = "Problems";
        var (bar, row) = _ui.Toolbar();
        _problemFilters = new Button[Enum.GetValues<ProblemFilter>().Length];
        var group = new ButtonGroup();
        foreach (var filter in Enum.GetValues<ProblemFilter>())
        {
            var f = filter;
            var button = _ui.ToggleButton(filter.ToString(), filter == _problemFilter, on => { if (on) { _problemFilter = f; RebuildProblems(); } });
            button.ButtonGroup = group;
            _problemFilters[(int)filter] = button;
            row.AddChild(button);
        }
        row.AddChild(DockUi.Spacer());
        var convert = _ui.Button("Convert combos to macros…", ConfirmConvertCombos, "Reload",
            "Combos are superseded by macros: turn every combo in the project into the macro it stands for (you are told first what a macro cannot keep).");
        convert.Name = ConvertCombosName;
        convert.Visible = false;
        row.AddChild(convert);
        row.AddChild(_ui.Button("Revalidate", Revalidate, "Reload", "Check every mapping context again."));
        page.AddChild(bar);

        var center = _ui.Column(12);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) margin.AddThemeConstantOverride(side, _ui.Px(14));
        margin.AddChild(center);
        var stats = _ui.Row(10);
        stats.AddChild(_ui.StatCard("Errors", out _errorStat, out _));
        stats.AddChild(_ui.StatCard("Warnings", out _warningStat, out _));
        stats.AddChild(_ui.StatCard("Contexts checked", out _checkedStat, out _));
        center.AddChild(stats);

        _problems = new Tree
        {
            Columns = 4, ColumnTitlesVisible = true, HideRoot = true, SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        string[] titles = { "Severity", "Rule", "Resource", "Context" };
        for (int c = 0; c < titles.Length; c++)
        {
            _problems.SetColumnTitle(c, titles[c]);
            _problems.SetColumnTitleAlignment(c, HorizontalAlignment.Left);
        }
        _problems.SetColumnExpandRatio(1, 2);
        _problems.SetColumnExpandRatio(2, 2);
        _problems.AddThemeStyleboxOverride("panel", _ui.Box(_ui.Surface, _ui.Line, radius: 5));
        _problems.AddThemeStyleboxOverride("selected", _ui.Box(_ui.Selection, radius: 0));
        _problems.AddThemeStyleboxOverride("selected_focus", _ui.Box(_ui.Selection, _ui.Accent with { A = 0.5f }, radius: 0));
        _problems.ItemSelected += () =>
        {
            int index = _problems.GetSelected()?.GetMetadata(0).AsInt32() ?? -1;
            _selectedIssue = index >= 0 && index < _issues.Count ? _issues[index] : null;
            UpdateIssueDetails();
        };
        _problems.ItemActivated += GoToIssue;
        center.AddChild(_problems);

        page.AddChild(_ui.ThreePane(null, margin, BuildIssueDetails(), "problems", rightWidth: 315));
        page.GetChild<Control>(1).SizeFlagsVertical = SizeFlags.ExpandFill;
        return page;
    }

    private Control BuildIssueDetails()
    {
        var (scroll, body) = _ui.ScrollPane(_ui.Pane);
        body.AddChild(_ui.Subheading("Issue details"));
        _issueTitle = _ui.Heading("No issue selected");
        body.AddChild(_issueTitle);
        _issueDetails = _ui.Column(10);
        body.AddChild(_issueDetails);
        _issueMessage = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _issueDetails.AddChild(_issueMessage);
        _issueFacts = _ui.KeyValues();
        _issueDetails.AddChild(_issueFacts);
        _issueDetails.AddChild(_ui.Rule());
        _goToIssue = _ui.PrimaryButton("Go to mapping", GoToIssue, "ExternalLink");
        _issueDetails.AddChild(_goToIssue);
        _markIssue = _ui.Button("Mark intentional", ToggleIntentional, tooltip: "Keep this issue out of the way: it is still checked, and listed under Intentional. Saved with the mapping context (or the action).");
        _issueDetails.AddChild(_markIssue);
        _issueDetails.Visible = false;
        return scroll;
    }

    private bool Shows(BindingIssue issue) => _problemFilter switch
    {
        ProblemFilter.Intentional => issue.IsIntentional,
        _ when issue.IsIntentional => false,
        ProblemFilter.Errors => issue.Severity == IssueSeverity.Error,
        ProblemFilter.Warnings => issue.Severity == IssueSeverity.Warning,
        ProblemFilter.Info => issue.Severity == IssueSeverity.Info,
        _ => true,
    };

    private void RebuildProblems()
    {
        if (_problems == null) return;
        var open = _issues.Where(i => !i.IsIntentional).ToList();
        int errors = open.Count(i => i.Severity == IssueSeverity.Error);
        int warnings = open.Count(i => i.Severity == IssueSeverity.Warning);
        int infos = open.Count(i => i.Severity == IssueSeverity.Info);
        int intentional = _issues.Count - open.Count;
        _problemFilters[(int)ProblemFilter.All].Text = $"All ({open.Count})";
        _problemFilters[(int)ProblemFilter.Errors].Text = $"Errors ({errors})";
        _problemFilters[(int)ProblemFilter.Warnings].Text = $"Warnings ({warnings})";
        _problemFilters[(int)ProblemFilter.Info].Text = $"Info ({infos})";
        _problemFilters[(int)ProblemFilter.Intentional].Text = $"Intentional ({intentional})";
        _errorStat.Text = errors.ToString();
        _errorStat.AddThemeColorOverride("font_color", errors > 0 ? _ui.Error : _ui.Text);
        _warningStat.Text = warnings.ToString();
        _warningStat.AddThemeColorOverride("font_color", warnings > 0 ? _ui.Warning : _ui.Text);
        _checkedStat.Text = _contexts.Count.ToString();

        _problems.Clear();
        var root = _problems.CreateItem();
        TreeItem reselect = null;
        var ordered = _issues.Select((issue, index) => (issue, index)).Where(x => Shows(x.issue)).OrderByDescending(x => x.issue.Severity).ToList();
        foreach (var (issue, index) in ordered)
        {
            var item = _problems.CreateItem(root);
            var (icon, colour) = issue.Severity switch
            {
                IssueSeverity.Error => (_ui.Icon("StatusError"), _ui.Error),
                IssueSeverity.Warning => (_ui.Icon("StatusWarning"), _ui.Warning),
                _ => (_ui.Icon("NodeInfo"), _ui.Muted),
            };
            item.SetIcon(0, icon);
            LimitIcon(item, 0);
            item.SetText(0, issue.Severity.ToString());
            item.SetCustomColor(0, colour);
            item.SetText(1, issue.RuleTitle);
            item.SetTooltipText(1, issue.Message);
            item.SetText(2, ResourceOf(issue));
            if (_ui.MonoFont != null) item.SetCustomFont(2, _ui.MonoFont);
            item.SetText(3, issue.Context?.Name ?? "—");
            item.SetMetadata(0, index);
            item.CustomMinimumHeight = _ui.Px(28);
            if (_selectedIssue != null && issue.Key == _selectedIssue.Key && issue.Context == _selectedIssue.Context) reselect = item;
        }
        if (ordered.Count == 0)
        {
            var none = _problems.CreateItem(root);
            none.SetText(0, _problemFilter == ProblemFilter.Intentional ? "Nothing is marked intentional." : "No problems found.");
            none.SetIcon(0, _ui.Icon("StatusSuccess"));
            LimitIcon(none, 0);
            none.SetMetadata(0, -1);
            none.SetSelectable(0, false);
        }
        if (reselect != null)
        {
            reselect.Select(0);
            _selectedIssue = _issues[reselect.GetMetadata(0).AsInt32()];
        }
        else _selectedIssue = null;
        UpdateIssueDetails();
    }

    private static string ResourceOf(BindingIssue issue)
    {
        if (issue.Binding?.Source != null) return $"{issue.Action?.Name ?? "?"} · {InputSourcePath.Format(issue.Binding.Source)}";
        if (issue.Action != null) return issue.Action.Name.Length > 0 ? issue.Action.Name : "(unnamed action)";
        return issue.Context?.Name ?? "—";
    }

    private void UpdateIssueDetails()
    {
        if (_issueDetails == null) return;
        var issue = _selectedIssue;
        _issueDetails.Visible = issue != null;
        _issueTitle.Text = issue?.RuleTitle ?? "No issue selected";
        _issueTitle.AddThemeColorOverride("font_color", issue?.Severity switch
        {
            IssueSeverity.Error => _ui.Error,
            IssueSeverity.Warning => _ui.Warning,
            _ => _ui.Text,
        });
        if (issue == null) return;
        _issueMessage.Text = issue.Message;
        foreach (var child in _issueFacts.GetChildren()) child.QueueFree();
        _ui.AddKeyValue(_issueFacts, "Severity", issue.Severity.ToString());
        _ui.AddKeyValue(_issueFacts, "Context", issue.Context?.Name ?? "—");
        _ui.AddKeyValue(_issueFacts, "Action", issue.Action?.Name ?? "—");
        if (issue.Binding?.Source != null) _ui.AddKeyValue(_issueFacts, "Input", InputSourcePath.Format(issue.Binding.Source));
        _ui.AddKeyValue(_issueFacts, "Rule", issue.Rule);
        _goToIssue.Text = issue.Rule == IssueRules.Layout ? "Go to layout" : issue.BindingIndex >= 0 ? "Go to mapping" : issue.Context != null ? "Go to mapping context" : "Go to action";
        _markIssue.Text = issue.IsIntentional ? "Restore (not intentional)" : "Mark intentional";
    }

    private void GoToIssue()
    {
        var issue = _selectedIssue;
        if (issue == null) return;
        if (issue.Rule == IssueRules.Layout)
        {
            GoToLayout(issue.Subject);
            return;
        }
        if (issue.Context != null)
        {
            var entry = _contexts.FirstOrDefault(c => c.Context == issue.Context);
            if (entry.Context != null) SelectMapping(entry.Path, issue.BindingIndex);
        }
        else if (issue.Action != null) Reveal(issue.Action);
    }

    /// <summary>Marks the selected issue intentional, or restores it, undoably: in its context, or for an action's own issue in the action.</summary>
    private void ToggleIntentional()
    {
        var issue = _selectedIssue;
        if (issue == null) return;
        var owner = (Resource)issue.Context ?? issue.Action;
        if (owner == null) return;
        var marks = (issue.Context != null ? issue.Context.IntentionalIssues : issue.Action.IntentionalIssues) ?? Array.Empty<string>();
        var updated = issue.IsIntentional ? marks.Where(k => k != issue.Key).ToArray() : marks.Append(issue.Key).Distinct().ToArray();
        string label = issue.IsIntentional ? $"Restore issue: {issue.RuleTitle}" : $"Mark issue intentional: {issue.RuleTitle}";
        if (issue.Context != null)
        {
            var entry = _contexts.FirstOrDefault(c => c.Context == issue.Context);
            if (entry.Context == null) return;
            var undo = _plugin.GetUndoRedo();
            undo.CreateAction(label);
            undo.AddDoProperty(issue.Context, EnhancedInputMappingContext.PropertyName.IntentionalIssues, updated);
            undo.AddUndoProperty(issue.Context, EnhancedInputMappingContext.PropertyName.IntentionalIssues, marks);
            undo.AddDoMethod(this, MethodName.SaveContext, entry.Path);
            undo.AddUndoMethod(this, MethodName.SaveContext, entry.Path);
            undo.CommitAction();
        }
        else ChangeAction(label, issue.Action, EnhancedInputAction.PropertyName.IntentionalIssues, updated);
    }
}
#endif
