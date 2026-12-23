namespace StichIT.Core;

public enum StrokeKind
{
    /// <summary>Gestickte Stiche abhaken oder den Haken entfernen.</summary>
    Mark,
    Paint,
    Erase,
}

/// <summary>Ändert ein Muster: abhaken, malen, radieren, füllen, Garne hinzufügen und ersetzen. Alle Änderungen
/// stehen in einer gemeinsamen Folge für Rückgängig; ein Strich (Stift auf bis ab) ist ein Schritt.</summary>
public sealed class PatternEditor
{
    private const int MaxSteps = 500, MaxChanges = 4_000_000, MaxDirty = 20_000;
    private readonly record struct CellChange(int Index, byte OldColor, byte NewColor, bool OldDone, bool NewDone);
    /// <summary>Old = null: Platz kam neu dazu.</summary>
    private readonly record struct ColorChange(int Slot, PatternColor? Old, PatternColor New);
    private sealed class Step
    {
        public readonly List<ColorChange> Colors = new();
        public readonly List<CellChange> Cells = new();
        public bool IsEmpty => Colors.Count == 0 && Cells.Count == 0;
    }

    private readonly List<Step> _undo = new(), _redo = new();
    private readonly int[] _total = new int[Pattern.MaxColors], _done = new int[Pattern.MaxColors];
    private readonly List<int> _dirty = new();
    private bool _allDirty;
    private Step? _stroke;
    private StrokeKind _kind;
    private bool? _value;
    private int _color, _lastX, _lastY;

    public Pattern Pattern { get; }
    /// <summary>Stiche je Platz in <see cref="Pattern.Colors"/>.</summary>
    public IReadOnlyList<int> TotalByColor => _total;
    public IReadOnlyList<int> DoneByColor => _done;
    public int Done { get; private set; }
    public int Total { get; private set; }
    /// <summary>Steigt mit jeder Änderung an einem Kästchen.</summary>
    public int Version { get; private set; }
    public int DoneVersion { get; private set; }
    public int CellVersion { get; private set; }
    public int PaletteVersion { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    /// <summary>Nach einem fertigen Schritt, Rückgängig oder Wiederholen.</summary>
    public event Action? Changed;

    public PatternEditor(Pattern p)
    {
        Pattern = p;
        for (int i = 0; i < p.Cells.Length; i++)
        {
            if (p.Cells[i] == Pattern.Empty) continue;
            Total++; _total[p.Cells[i]]++;
            if (p.Done[i]) { Done++; _done[p.Cells[i]]++; }
        }
    }

    // ------------------------------------------------------------------ Striche

    /// <param name="color">Malen: die Farbe. Abhaken: nur diese Farbe, -1 = alle.</param>
    /// <param name="value">Abhaken oder Haken entfernen; null = das erste getroffene Kästchen entscheidet (umschalten).</param>
    public void Begin(StrokeKind kind, int x, int y, int color = -1, bool? value = null)
    {
        if (kind == StrokeKind.Paint && !IsUsable(color)) throw new ArgumentOutOfRangeException(nameof(color));
        End();
        _stroke = new(); _kind = kind; _color = color; _value = value; _lastX = x; _lastY = y;
        Touch(x, y);
    }

    /// <summary>Strich bis zu diesem Kästchen weiterführen, ohne bei schneller Bewegung Lücken zu lassen.</summary>
    public void Extend(int x, int y)
    {
        if (_stroke == null) return;
        int n = Math.Max(Math.Abs(x - _lastX), Math.Abs(y - _lastY));
        for (int i = 1; i <= n; i++)
            Touch(_lastX + (int)Math.Round((x - _lastX) * i / (double)n), _lastY + (int)Math.Round((y - _lastY) * i / (double)n));
        _lastX = x; _lastY = y;
    }

    /// <returns>Zahl der geänderten Kästchen.</returns>
    public int End()
    {
        if (_stroke is not { } s) return 0;
        _stroke = null;
        return Commit(s);
    }

    /// <summary>Angefangenen Strich verwerfen, z. B. wenn ein zweiter Finger dazukommt.</summary>
    public void Cancel()
    {
        if (_stroke is not { } s) return;
        _stroke = null;
        Revert(s);
    }

    private void Touch(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Pattern.Width || y >= Pattern.Height) return;
        int i = y * Pattern.Width + x;
        byte c = Pattern.Cells[i];
        switch (_kind)
        {
            case StrokeKind.Paint: Change(_stroke!, i, (byte)_color, false); break;
            case StrokeKind.Erase: Change(_stroke!, i, Pattern.Empty, false); break;
            case StrokeKind.Mark when c != Pattern.Empty && (_color < 0 || c == _color):
                _value ??= !Pattern.Done[i];
                if (Pattern.Done[i] != _value) Set(_stroke!, i, c, _value.Value);
                break;
        }
    }

    // ------------------------------------------------------------------ Einzelne Schritte

    /// <summary>Zusammenhängende Fläche gleicher Farbe (auch leere) füllen; schräge Nachbarn zählen nicht dazu.</summary>
    public int Fill(int x, int y, int color)
    {
        if (!IsUsable(color)) throw new ArgumentOutOfRangeException(nameof(color));
        if (x < 0 || y < 0 || x >= Pattern.Width || y >= Pattern.Height) return 0;
        End();
        int w = Pattern.Width;
        byte from = Pattern.Cells[y * w + x];
        if (from == color) return 0;
        var step = new Step();
        var open = new Stack<int>();
        void Visit(int i) { if (Pattern.Cells[i] == from) { Change(step, i, (byte)color, false); open.Push(i); } }
        Visit(y * w + x);
        while (open.TryPop(out int i))
        {
            int cx = i % w;
            if (cx > 0) Visit(i - 1);
            if (cx < w - 1) Visit(i + 1);
            if (i >= w) Visit(i - w);
            if (i < Pattern.Cells.Length - w) Visit(i + w);
        }
        return Commit(step);
    }

    /// <summary>Garn ins Muster aufnehmen. Liefert den Platz, oder -1 wenn alle Plätze belegt sind.</summary>
    public int AddThread(Thread t)
    {
        End();
        int slot = SlotOf(t);
        if (slot >= 0) return slot;
        slot = Pattern.ColorList.FindIndex(c => c.Hidden);
        if (slot < 0 && Pattern.Colors.Count < Pattern.MaxColors) slot = Pattern.Colors.Count;
        if (slot < 0) return -1;
        var step = new Step();
        SetColor(step, slot, new PatternColor(t, slot < Pattern.Colors.Count ? Pattern.Colors[slot].Symbol : FreeSymbol()));
        Commit(step);
        return slot;
    }

    /// <summary>Ein Garn überall durch ein anderes ersetzen. Ist das neue schon im Muster, werden beide zusammengelegt.
    /// Haken bleiben stehen. Liefert den Platz des neuen Garns.</summary>
    public int ReplaceThread(int slot, Thread t)
    {
        if (!IsUsable(slot)) throw new ArgumentOutOfRangeException(nameof(slot));
        End();
        if (Pattern.Colors[slot].Thread == t) return slot;
        var step = new Step();
        int target = SlotOf(t);
        if (target < 0) { SetColor(step, slot, Pattern.Colors[slot] with { Thread = t }); Commit(step); return slot; }
        for (int i = 0; i < Pattern.Cells.Length; i++)
            if (Pattern.Cells[i] == slot) Set(step, i, (byte)target, Pattern.Done[i]);
        SetColor(step, slot, Pattern.Colors[slot] with { Hidden = true });
        Commit(step);
        return target;
    }

    /// <summary>Alle Haken entfernen.</summary>
    public void ClearDone()
    {
        End();
        var step = new Step();
        for (int i = 0; i < Pattern.Done.Length; i++) if (Pattern.Done[i]) Set(step, i, Pattern.Cells[i], false);
        Commit(step);
    }

    private bool IsUsable(int slot) => slot >= 0 && slot < Pattern.Colors.Count && !Pattern.Colors[slot].Hidden;
    private int SlotOf(Thread t) => Pattern.ColorList.FindIndex(c => !c.Hidden && c.Thread == t);

    private char FreeSymbol()
    {
        var used = Pattern.Colors.Select(c => c.Symbol).ToHashSet();
        return Enumerable.Range(0, Pattern.MaxColors + 1).Select(Symbols.Get).First(s => !used.Contains(s));
    }

    // ------------------------------------------------------------------ Rückgängig

    public void Undo()
    {
        End();
        if (_undo.Count == 0) return;
        var s = _undo[^1]; _undo.RemoveAt(_undo.Count - 1); _redo.Add(s);
        Revert(s);
        Changed?.Invoke();
    }

    public void Redo()
    {
        End();
        if (_redo.Count == 0) return;
        var s = _redo[^1]; _redo.RemoveAt(_redo.Count - 1); _undo.Add(s);
        foreach (var c in s.Colors) PutColor(c.Slot, c.New);
        foreach (var c in s.Cells) Put(c.Index, c.NewColor, c.NewDone);
        Changed?.Invoke();
    }

    private void Revert(Step s)
    {
        for (int i = s.Cells.Count - 1; i >= 0; i--) Put(s.Cells[i].Index, s.Cells[i].OldColor, s.Cells[i].OldDone);
        for (int i = s.Colors.Count - 1; i >= 0; i--) PutColor(s.Colors[i].Slot, s.Colors[i].Old);
    }

    private int Commit(Step s)
    {
        if (s.IsEmpty) return 0;
        _undo.Add(s);
        _redo.Clear();
        long changes = _undo.Sum(u => (long)u.Cells.Count);
        while (_undo.Count > 1 && (_undo.Count > MaxSteps || changes > MaxChanges)) { changes -= _undo[0].Cells.Count; _undo.RemoveAt(0); }
        Changed?.Invoke();
        return s.Cells.Count;
    }

    // ------------------------------------------------------------------ Kästchen und Plätze setzen

    /// <summary>Andere Farbe heißt: neu zu sticken, der Haken entfällt. Gleiche Farbe ändert nichts.</summary>
    private void Change(Step s, int i, byte color, bool done)
    {
        if (Pattern.Cells[i] != color) Set(s, i, color, done);
    }

    private void Set(Step s, int i, byte color, bool done)
    {
        s.Cells.Add(new CellChange(i, Pattern.Cells[i], color, Pattern.Done[i], done));
        Put(i, color, done);
    }

    private void Put(int i, byte color, bool done)
    {
        byte old = Pattern.Cells[i]; bool oldDone = Pattern.Done[i];
        if (old != Pattern.Empty) { Total--; _total[old]--; if (oldDone) { Done--; _done[old]--; } }
        if (color != Pattern.Empty) { Total++; _total[color]++; if (done) { Done++; _done[color]++; } }
        Pattern.Cells[i] = color; Pattern.Done[i] = done;
        Version++;
        if (old != color)
        {
            CellVersion++;
            if (_dirty.Count < MaxDirty) _dirty.Add(i); else _allDirty = true;
        }
        if (oldDone != done) DoneVersion++;
    }

    private void SetColor(Step s, int slot, PatternColor c)
    {
        s.Colors.Add(new ColorChange(slot, slot < Pattern.Colors.Count ? Pattern.Colors[slot] : null, c));
        PutColor(slot, c);
    }

    private void PutColor(int slot, PatternColor? c)
    {
        if (c == null) Pattern.ColorList.RemoveAt(slot);
        else if (slot == Pattern.ColorList.Count) Pattern.ColorList.Add(c);
        else Pattern.ColorList[slot] = c;
        PaletteVersion++;
    }

    /// <summary>Kästchen mit neuer Farbe seit dem letzten Aufruf, für die Anzeige; null = zu viele, alles neu zeichnen.</summary>
    public int[]? TakeDirty()
    {
        var cells = _allDirty ? null : _dirty.ToArray();
        _dirty.Clear(); _allDirty = false;
        return cells;
    }
}
