namespace JoinCode.Abstractions.LLM.Chat;

public static class ToolListDriftClassifier {
    /// <summary>分类工具列表漂移类型。</summary>
    /// <param name="before">变更前工具规格列表。</param>
    /// <param name="after">变更后工具规格列表。</param>
    public static ToolDriftReport Classify(IReadOnlyList<ToolSpec> before, IReadOnlyList<ToolSpec> after) {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.Count == 0 && after.Count == 0) return new ToolDriftReport { Kind = ToolDriftKind.Identity, Summary = "Both empty" };
        if (before.Count == 0) return BuildAddedReport(ToolDriftKind.Append, after.Select(a => a.Name).ToList(), $"All {after.Count} tools are new");
        var beforeByName = before.ToDictionary(static t => t.Name, StringComparer.Ordinal);
        var afterByName = after.ToDictionary(static t => t.Name, StringComparer.Ordinal);
        var removedNames = before.Where(b => !afterByName.ContainsKey(b.Name)).Select(b => b.Name).ToList();
        if (removedNames.Count > 0) {
            return new ToolDriftReport { Kind = ToolDriftKind.Remove, RemovedNames = removedNames, Summary = $"Removed: {string.Join(", ", removedNames)}" };
        }
        var addedNames = after.Where(a => !beforeByName.ContainsKey(a.Name)).Select(a => a.Name).ToList();
        if (addedNames.Count > 0) {
            return IsAppendOnly(before, after, addedNames)
                ? BuildAddedReport(ToolDriftKind.Append, addedNames, $"Appended: {string.Join(", ", addedNames)}")
                : BuildAddedReport(ToolDriftKind.Reorder, addedNames, $"Non-append addition with {addedNames.Count} new tools");
        }
        var reordered = FindReorderReport(before, after);
        if (reordered is not null) return reordered;
        var editedNames = before.Where((b, i) => !ContentEquals(b, after[i])).Select(b => b.Name).ToList();
        if (editedNames.Count > 0) {
            return new ToolDriftReport { Kind = ToolDriftKind.Edit, EditedNames = editedNames, Summary = $"Edited: {string.Join(", ", editedNames)}" };
        }
        return new ToolDriftReport { Kind = ToolDriftKind.Identity, Summary = "No change" };
    }

    private static ToolDriftReport BuildAddedReport(ToolDriftKind kind, List<string> addedNames, string summary) =>
        new() { Kind = kind, AddedNames = addedNames, Summary = summary };

    private static ToolDriftReport? FindReorderReport(IReadOnlyList<ToolSpec> before, IReadOnlyList<ToolSpec> after) {
        var nameOrderChanged = false;
        for (var i = 0; i < before.Count; i++) {
            if (after[i].Name != before[i].Name) { nameOrderChanged = true; break; }
        }
        if (!nameOrderChanged) return null;
        var reorderedNames = new List<string>();
        for (var i = 0; i < before.Count; i++) {
            if (after[i].Name != before[i].Name) reorderedNames.Add($"{before[i].Name}→{after[i].Name}");
        }
        return new ToolDriftReport {
            Kind = ToolDriftKind.Reorder, ReorderedNames = reorderedNames,
            Summary = $"Reordered: {string.Join(", ", reorderedNames)}"
        };
    }

    private static bool IsAppendOnly(IReadOnlyList<ToolSpec> before, IReadOnlyList<ToolSpec> after, IReadOnlyList<string> addedNames) {
        if (after.Count != before.Count + addedNames.Count) {
            return false;
        }

        for (var i = 0; i < before.Count; i++) {
            if (after[i].Name != before[i].Name || !ContentEquals(before[i], after[i])) {
                return false;
            }
        }

        return true;
    }

    private static bool ContentEquals(ToolSpec a, ToolSpec b) {
        if (a.Name != b.Name) return false;
        if (a.Description != b.Description) return false;
        if (a.InputSchemaJson != b.InputSchemaJson) return false;
        return true;
    }
}