#if TOOLS
using System;
using Godot;

namespace GodotEnhancedInput;

/// <summary>
/// How the dock saves a Godot resource (<c>.tres</c>, <c>.res</c>) with a verified backup of any file that was there (#120).
/// <see cref="ResourceSaver.Save(Resource, string, ResourceSaver.SaverFlags)"/> writes over its target, and on a full
/// disk it can leave the target empty while reporting success. So the dock's saves go through <see cref="Save(Resource, string)"/>:
/// <list type="number">
/// <item>An existing file is first copied byte for byte to a new file beside it (checked by reading it back). If that
/// copy cannot be made, nothing is saved and the file is left as it was.</item>
/// <item>The resource is saved by Godot's own saver to the same path, as before, so its path, uid, references, format
/// and the resource object the editor holds stay what they are.</item>
/// <item>The result is checked on disk: the save reported success, and the file loads again with every stored property
/// (of the resource and its sub-resources) equal to the resource that was saved. The saver's report alone is not
/// trusted, and neither is a load alone: a text resource cut part way still loads.</item>
/// <item>If anything failed, the copy is renamed back over the target (a rename needs no new space), so the file is
/// exactly what it was, uid header included. A new file that failed is removed. The error is returned and pushed as an
/// editor error, which says what is on disk and that the resource as the editor holds it is not saved.</item>
/// </list>
/// The copy is named <c>&lt;file&gt;.&lt;8 hex digits&gt;.gei-save-backup</c> and removed once the save is done. If
/// putting it back fails, the target is read again (#173): when it still holds the original bytes, the save never
/// changed it (on Windows, a lock or the read-only attribute refuses the save and the rename for the same reason), so
/// the copy is removed and the file is reported unchanged. When the target differs or cannot be read, the copy is kept
/// and its name is pushed as an error, so the previous content stays recoverable. A copy that cannot be removed is
/// kept and named. Nothing here rolls back the edit in the editor or touches Godot's own temporary files.
/// </summary>
internal static class SafeResourceSave
{
    /// <summary>Where to find recovery details after a failed save.</summary>
    internal const string FailureNote = "See the editor Output for details.";

    /// <summary>
    /// The dock's status line for a failed save: the file, what went wrong (a check mismatch is said in words, not only
    /// as <see cref="Error.FileCorrupt"/>, which reads like damage), and with <paramref name="edit"/> that the change the
    /// editor shows is not in the file.
    /// </summary>
    internal static string Failure(string path, Error error, bool edit)
        => $"Could not save {path}: {Reason(error)}. {(edit ? "The editor still shows the change, but it is not saved. " : "")}{FailureNote}";

    // The error, with the one the check returns explained.
    private static string Reason(Error error)
        => error == Error.FileCorrupt ? "the file on disk did not match the resource after saving (FileCorrupt)" : error.ToString();

    /// <summary>Saves <paramref name="resource"/> to <paramref name="path"/> with Godot's saver, keeping the previous file on any failure.</summary>
    internal static Error Save(Resource resource, string path)
        => Save(resource, path, () => ResourceSaver.Save(resource, path));

    /// <summary>
    /// <see cref="Save(Resource, string)"/> with the save step given: the tests pass one that fails the ways a full disk
    /// does (an error, or an empty or cut file reported as success). An exception from the step puts the previous file
    /// back and is thrown again. A failure is also pushed as an editor error (Output panel), because several dock
    /// operations set their own status line right after saving, which would hide the failure there.
    /// </summary>
    internal static Error Save(Resource resource, string path, Func<Error> save)
    {
        if (resource == null || !TextFiles.IsWritablePath(path))
        {
            GD.PushError($"[GodotEnhancedInput] Could not save {path}: {Error.InvalidParameter}.");
            return Error.InvalidParameter;
        }
        bool existed = FileAccess.FileExists(path);
        string backup = null;
        byte[] original = null;
        if (existed)
        {
            var read = TextFiles.ReadBytes(path, int.MaxValue - 1, out original);
            if (read != Error.Ok) return Refused(path, read);
            backup = TextFiles.FreeName(path, "gei-save-backup");
            if (backup == null) return Refused(path, Error.AlreadyExists);
            var kept = TextFiles.WriteBytes(backup, original, replace: false);
            if (kept != Error.Ok) return Refused(path, kept);   // no room even for the copy: the file is untouched
        }

        Error saved;
        try
        {
            saved = save();
            if (saved == Error.Ok) saved = Check(resource, path);
        }
        catch
        {
            GD.PushError($"[GodotEnhancedInput] Could not save {path}: the save step threw. {Undo(path, original, backup)}");
            throw;
        }
        if (saved != Error.Ok)
        {
            GD.PushError($"[GodotEnhancedInput] Could not save {path}: {Reason(saved)}. {Undo(path, original, backup)}");
            return saved;
        }
        if (backup != null && Remove(backup) != Error.Ok)
            GD.PushWarning($"[GodotEnhancedInput] Saved {path}, but its backup {backup} could not be removed; it holds the previous content and can be deleted.");
        return Error.Ok;
    }

    // A save refused before anything was written: the file is as it was.
    private static Error Refused(string path, Error error)
    {
        GD.PushError($"[GodotEnhancedInput] Could not save {path}: {error}. The file was not changed; {Unsaved}");
        return error;
    }

    private const string Unsaved = "the resource as the editor holds it is not saved.";

    // The saved file must load again and hold what was saved: every stored property of the resource and of its
    // sub-resources, compared with the resource in memory (external resources by path). Loading is not enough: a text
    // resource cut part way still loads, without the properties after the cut. Loaded without the cache, so the
    // editor's resource is not replaced.
    private static Error Check(Resource resource, string path)
    {
        if (!FileAccess.FileExists(path)) return Error.FileNotFound;
        var loaded = ResourceLoader.Load(path, string.Empty, ResourceLoader.CacheMode.Ignore);
        return loaded != null && SameResource(resource, loaded, 0, nested: false) ? Error.Ok : Error.FileCorrupt;
    }

    // Deeper than any graph the dock saves; a graph past it is not taken as saved.
    private const int MaxDepth = 256;

    private static bool SameResource(Resource saved, Resource loaded, int depth, bool nested)
    {
        if (depth > MaxDepth) return false;
        // An external resource is saved as a reference to its own file: the path is what must match.
        if (nested && IsExternal(saved)) return IsExternal(loaded) && saved.ResourcePath == loaded.ResourcePath;
        if (saved.GetType() != loaded.GetType() || saved.GetClass() != loaded.GetClass()) return false;
        foreach (var property in saved.GetPropertyList())
        {
            var usage = (PropertyUsageFlags)property["usage"].AsInt64();
            if ((usage & PropertyUsageFlags.Storage) == 0) continue;
            var name = property["name"].AsStringName();
            if (name == Resource.PropertyName.ResourcePath || name == Resource.PropertyName.ResourceSceneUniqueId) continue;
            if (!Same(saved.Get(name), loaded.Get(name), depth + 1)) return false;
        }
        return true;
    }

    private static bool IsExternal(Resource resource)
        => !string.IsNullOrEmpty(resource.ResourcePath) && !resource.ResourcePath.Contains("::", StringComparison.Ordinal);

    private static bool Same(Variant saved, Variant loaded, int depth)
    {
        if (depth > MaxDepth || saved.VariantType != loaded.VariantType) return false;
        switch (saved.VariantType)
        {
            case Variant.Type.Object:
                var a = saved.AsGodotObject();
                var b = loaded.AsGodotObject();
                if (a == null || b == null) return a == null && b == null;
                return a is Resource ra && b is Resource rb ? SameResource(ra, rb, depth + 1, nested: true) : a.GetClass() == b.GetClass();
            case Variant.Type.Array:
            {
                using var x = saved.AsGodotArray();
                using var y = loaded.AsGodotArray();
                if (x.Count != y.Count) return false;
                for (int i = 0; i < x.Count; i++)
                    if (!Same(x[i], y[i], depth + 1)) return false;
                return true;
            }
            case Variant.Type.Dictionary:
            {
                using var x = saved.AsGodotDictionary();
                using var y = loaded.AsGodotDictionary();
                if (x.Count != y.Count) return false;
                foreach (var (key, value) in x)
                    if (!y.TryGetValue(key, out var other) || !Same(value, other, depth + 1)) return false;
                return true;
            }
            default:
                return GD.VarToStr(saved) == GD.VarToStr(loaded);
        }
    }

    // Puts the previous file back (or removes a new file the failed save left), then lets the editor read it again.
    // Returns what is on disk now, for the error. When the rename back fails, the target is read again: only a target
    // that still holds the original bytes, byte for byte, is reported unchanged and lets the copy go.
    private static string Undo(string path, byte[] original, string backup)
    {
        string target = ProjectSettings.GlobalizePath(path);
        string outcome;
        if (original == null)
            outcome = !FileAccess.FileExists(path) || DirAccess.RemoveAbsolute(target) == Error.Ok
                ? $"No file was left; {Unsaved}"
                : $"The incomplete resource at {path} could not be removed after a failed save; {Unsaved}";
        else if ((Faults.RestoreFails ? Error.Failed : DirAccess.RenameAbsolute(ProjectSettings.GlobalizePath(backup), target)) == Error.Ok)
            outcome = $"The file was put back as it was; {Unsaved}";
        else if (Unchanged(path, original))
            outcome = Remove(backup) == Error.Ok
                ? $"The file was left unchanged; {Unsaved}"
                : $"The file was left unchanged; {Unsaved} The copy made before saving, {backup}, could not be removed; it holds the same content and can be deleted.";
        else
            outcome = $"{path} could not be put back after a failed save; its previous content is in {backup}. The resource as the editor holds it is not saved.";
        if (Engine.IsEditorHint())
            EditorInterface.Singleton.GetResourceFilesystem().UpdateFile(path);
        return outcome;
    }

    // The target holds exactly the bytes it held before the save. Unreadable, or read as more or other bytes: no.
    private static bool Unchanged(string path, byte[] original)
        => !Faults.RecheckFails
            && TextFiles.ReadBytes(path, original.Length, out var now) == Error.Ok
            && now.AsSpan().SequenceEqual(original);

    private static Error Remove(string backup)
        => Faults.BackupRemoveFails ? Error.Failed : DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(backup));

    /// <summary>
    /// Failures the tests inject where a real one cannot be made on demand on every platform (on Linux and macOS a
    /// read-only or open file can still be renamed over). Off unless a test sets them; never set by the plugin.
    /// </summary>
    internal static class Faults
    {
        /// <summary>Renaming the copy back over the target, after a failed save, fails.</summary>
        internal static bool RestoreFails;

        /// <summary>Reading the target again, after that rename failed, fails.</summary>
        internal static bool RecheckFails;

        /// <summary>Removing the copy fails.</summary>
        internal static bool BackupRemoveFails;

        internal static void Reset()
        {
            RestoreFails = false;
            RecheckFails = false;
            BackupRemoveFails = false;
        }
    }
}
#endif
