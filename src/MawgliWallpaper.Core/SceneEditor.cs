namespace MawgliWallpaper.Core;

public sealed class SceneEditor
{
    private readonly Stack<IEditorChange> _undo = new();
    private readonly Stack<IEditorChange> _redo = new();
    public Scene Scene { get; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool LastChangeWasExternal { get; private set; }

    public SceneEditor(Scene scene) => Scene = scene;

    public GameObject AddImage(string assetPath, string preferredName, Vector2 size)
    {
        GameObject? created = null;
        Change(() =>
        {
            created = new GameObject { Name = UniqueName(preferredName), Transform = { Size = size } };
            created.Components.Add(new ImageComponent { AssetPath = assetPath });
            Scene.Objects.Add(created);
        });
        return created!;
    }

    public GameObject AddImage(Guid assetId, string preferredName, Vector2 size)
    {
        GameObject? created = null;
        Change(() => { created = new GameObject { Name = UniqueName(preferredName), Transform = { Size = size } }; created.Components.Add(new ImageComponent { AssetId = assetId }); Scene.Objects.Add(created); });
        return created!;
    }

    public GameObject AddText() => AddWidget("Text", WithBlack(new TextComponent()), new Vector2(420, 100));
    public GameObject AddClock() => AddWidget("Clock", WithBlack(new ClockComponent()), new Vector2(300, 90));
    public GameObject AddDate() => AddWidget("Date", WithBlack(new DateComponent()), new Vector2(420, 80));

    public bool UpdateComponent<T>(Guid id, Action<T> update) where T : Component
    {
        var before = CloneScene(Scene); var component = Find(id)?.GetComponent<T>(); if (component is null) return false;
        update(component); if (Equivalent(before, Scene)) return false; PushScene(before); return true;
    }

    public bool UpdateObject(Guid id, Action<GameObject> update) => ChangeIf(() =>
    {
        var item = Find(id); if (item is null) return false; var before = CloneScene(Scene); update(item); return !Equivalent(before, Scene);
    });

    public bool Delete(Guid id) => ChangeIf(() =>
    {
        var index = IndexOf(id); if (index < 0) return false; Scene.Objects.RemoveAt(index); return true;
    });

    public bool Rename(Guid id, string name) => ChangeIf(() =>
    {
        var item = Find(id); if (item is null || string.IsNullOrWhiteSpace(name)) return false;
        var unique = UniqueName(name.Trim(), id); if (item.Name == unique) return false; item.Name = unique; return true;
    });

    public bool SetTransform(Guid id, Transform transform) => ChangeIf(() =>
    {
        var item = Find(id); if (item is null || SameTransform(item.Transform, transform)) return false; CopyTransform(transform, item.Transform);
        if (item.GetComponent<AnimationComponent>() is { HasBaseTransform:true } animation) CopyTransform(transform, animation.BaseTransform);
        return true;
    });

    public bool MoveUp(Guid id) => Move(id, -1);
    public bool MoveDown(Guid id) => Move(id, 1);
    public bool Reorder(Guid id, int insertionIndex) => ChangeIf(() =>
    {
        var oldIndex = IndexOf(id); if (oldIndex < 0) return false;
        insertionIndex = Math.Clamp(insertionIndex, 0, Scene.Objects.Count); var item = Scene.Objects[oldIndex]; Scene.Objects.RemoveAt(oldIndex);
        if (insertionIndex > oldIndex) insertionIndex--; if (insertionIndex == oldIndex) { Scene.Objects.Insert(oldIndex, item); return false; }
        Scene.Objects.Insert(insertionIndex, item); return true;
    });

    public GameObject? Duplicate(Guid id)
    {
        GameObject? duplicate = null;
        ChangeIf(() =>
        {
            var index = IndexOf(id); if (index < 0) return false;
            duplicate = CloneObject(Scene.Objects[index], true); duplicate.Name = UniqueName($"{Scene.Objects[index].Name} Copy");
            Scene.Objects.Insert(index + 1, duplicate); return true;
        });
        return duplicate;
    }

    public Scene Capture() => CloneScene(Scene);
    public bool CommitExternalChange(Scene before)
    {
        if (Equivalent(before, Scene)) return false; PushScene(before); return true;
    }

    public bool ExecuteExternalChange(Action apply, Action revert)
    {
        apply(); _undo.Push(new ActionChange(revert, apply)); _redo.Clear(); return true;
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false; var change = _undo.Pop(); LastChangeWasExternal = change is ActionChange; _redo.Push(change.Apply(this)); return true;
    }
    public bool Redo()
    {
        if (_redo.Count == 0) return false; var change = _redo.Pop(); LastChangeWasExternal = change is ActionChange; _undo.Push(change.Apply(this)); return true;
    }

    private bool Move(Guid id, int delta) => ChangeIf(() =>
    {
        var index = IndexOf(id); var target = index + delta; if (index < 0 || target < 0 || target >= Scene.Objects.Count) return false;
        (Scene.Objects[index], Scene.Objects[target]) = (Scene.Objects[target], Scene.Objects[index]); return true;
    });
    private GameObject AddWidget(string name, Component component, Vector2 size)
    {
        GameObject? created = null;
        Change(() => { created = new GameObject { Name = UniqueName(name), Transform = { Size = size } }; created.Components.Add(component); Scene.Objects.Add(created); });
        return created!;
    }
    private static T WithBlack<T>(T component) where T : TextualComponent { component.Style.Color = new RgbaColor(0, 0, 0); return component; }
    private void Change(Action action) { var before = CloneScene(Scene); action(); PushScene(before); }
    private bool ChangeIf(Func<bool> action) { var before = CloneScene(Scene); if (!action()) return false; PushScene(before); return true; }
    private void PushScene(Scene before) { _undo.Push(new SceneChange(CloneScene(before))); _redo.Clear(); }
    private int IndexOf(Guid id) => Scene.Objects.FindIndex(x => x.Id == id);
    private GameObject? Find(Guid id) => Scene.Objects.FirstOrDefault(x => x.Id == id);
    private string UniqueName(string preferred, Guid? except = null)
    {
        var baseName = string.IsNullOrWhiteSpace(preferred) ? "Image" : preferred.Trim(); var candidate = baseName; var number = 2;
        while (Scene.Objects.Any(x => x.Id != except && x.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase))) candidate = $"{baseName} {number++}";
        return candidate;
    }
    private void Restore(Scene snapshot) { Scene.Objects.Clear(); foreach (var item in snapshot.Objects) Scene.Objects.Add(CloneObject(item, false)); }
    private static bool Equivalent(Scene left, Scene right) => System.Text.Json.JsonSerializer.Serialize(left) == System.Text.Json.JsonSerializer.Serialize(right);
    public static Scene CloneScene(Scene source) { var clone = new Scene(); foreach (var item in source.Objects) clone.Objects.Add(CloneObject(item, false)); return clone; }
    public static GameObject CloneObject(GameObject source, bool newId)
    {
        var clone = new GameObject { Id = newId ? Guid.NewGuid() : source.Id, Name = source.Name, Enabled = source.Enabled };
        CopyTransform(source.Transform, clone.Transform);
        foreach (var component in source.Components) clone.Components.Add(component switch
        {
            ImageComponent image => new ImageComponent { Enabled = image.Enabled, AssetId = image.AssetId, AssetPath = image.AssetPath },
            TextComponent text => new TextComponent { Enabled = text.Enabled, Content = text.Content, Style = CloneStyle(text.Style) },
            ClockComponent clock => new ClockComponent { Enabled = clock.Enabled, Format = clock.Format, ShowSeconds=clock.ShowSeconds, Use24Hour=clock.Use24Hour, Style = CloneStyle(clock.Style) },
            DateComponent date => new DateComponent { Enabled = date.Enabled, Format = date.Format, Culture = date.Culture, Style = CloneStyle(date.Style) },
            AnimationComponent animation => new AnimationComponent { Enabled = animation.Enabled, ActiveClipId = animation.ActiveClipId, HasBaseTransform=animation.HasBaseTransform, BaseTransform=CloneTransform(animation.BaseTransform), Clips = animation.Clips.Select(clip => CloneClip(clip, newId ? source.Id : null, clone.Id)).ToList() },
            InteractionComponent interaction => CloneInteraction(interaction),
            _ => throw new NotSupportedException($"Unsupported component: {component.GetType().Name}")
        });
        return clone;
    }
    private static void CopyTransform(Transform source, Transform target)
    {
        target.Position = source.Position; target.Size = new(Math.Max(1, source.Size.X), Math.Max(1, source.Size.Y)); target.Scale = source.Scale;
        target.Rotation = source.Rotation; target.Opacity = Math.Clamp(source.Opacity, 0, 1);
    }
    private static bool SameTransform(Transform a, Transform b) => a.Position == b.Position && a.Size == b.Size && a.Scale == b.Scale && a.Rotation == b.Rotation && a.Opacity == b.Opacity;
    private static Transform CloneTransform(Transform value) => new() { Position=value.Position,Size=value.Size,Scale=value.Scale,Rotation=value.Rotation,Opacity=value.Opacity };
    private static TextStyle CloneStyle(TextStyle style) => new() { FontFamily = style.FontFamily, FontSize = style.FontSize, Color = style.Color, Alignment = style.Alignment, VerticalAlignment=style.VerticalAlignment, Bold = style.Bold, Italic = style.Italic, Underline = style.Underline };
    private static InteractionComponent CloneInteraction(InteractionComponent source) => new() { Enabled=source.Enabled, Bindings=source.Bindings.ToDictionary(pair=>pair.Key,pair=>new InteractionBinding { Id=Guid.NewGuid(),Enabled=pair.Value.Enabled,Action=pair.Value.Action,AnimationClipId=pair.Value.AnimationClipId,Value=pair.Value.Value,ValueY=pair.Value.ValueY }) };
    private static AnimationClip CloneClip(AnimationClip clip, Guid? sourceId, Guid cloneId) => new() { Id = clip.Id, Name = clip.Name, Duration = clip.Duration, Loop = clip.Loop, Tracks = clip.Tracks.Select(track => new AnimationTrack { Id = track.Id, TargetObjectId = sourceId.HasValue && track.TargetObjectId == sourceId.Value ? cloneId : track.TargetObjectId, Property = track.Property, Keyframes = track.Keyframes.Select(key => new Keyframe { Id = key.Id, Time = key.Time, Value = key.Value, ValueY=key.ValueY, Interpolation = key.Interpolation }).ToList() }).ToList() };
    private interface IEditorChange { IEditorChange Apply(SceneEditor editor); }
    private sealed record SceneChange(Scene Snapshot) : IEditorChange
    {
        public IEditorChange Apply(SceneEditor editor) { var current = CloneScene(editor.Scene); editor.Restore(Snapshot); return new SceneChange(current); }
    }
    private sealed record ActionChange(Action Action, Action Inverse) : IEditorChange
    {
        public IEditorChange Apply(SceneEditor editor) { Action(); return new ActionChange(Inverse, Action); }
    }
}
