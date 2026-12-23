namespace StichIT.Core;

/// <summary>Abhaken gestickter Kreuzstiche. Ein Strich (Stift auf bis ab) ist ein Schritt für Rückgängig.</summary>
public sealed class StitchProgress
{
    private const int MaxUndo = 500;
    private sealed record Step(bool Value, List<int> Cells);

    private readonly List<Step> _undo = new(), _redo = new();
    private readonly int[] _byColor;
    private List<int>? _stroke;
    private bool? _value;
    private int _only = -1, _lastX, _lastY;

    public Pattern Pattern { get; }
    public IReadOnlyList<int> DoneByColor => _byColor;
    public int Done { get; private set; }
    public int Total { get; }
    /// <summary>Steigt mit jeder Änderung am Fortschritt.</summary>
    public int Version { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool InStroke => _stroke != null;
    /// <summary>Nach einem fertigen Strich, Rückgängig, Wiederholen oder Zurücksetzen.</summary>
    public event Action? Changed;

    public StitchProgress(Pattern p)
    {
        Pattern = p;
        _byColor = new int[p.Colors.Count];
        for (int i = 0; i < p.Cells.Length; i++)
        {
            if (p.Cells[i] == Pattern.Empty) continue;
            Total++;
            if (p.Done[i]) { Done++; _byColor[p.Cells[i]]++; }
        }
    }

    /// <param name="onlyColor">Nur diese Farbe ändern, -1 = alle.</param>
    /// <param name="value">Abhaken oder Haken entfernen; null = das erste getroffene Kästchen entscheidet (umschalten).</param>
    public void Begin(int x, int y, int onlyColor = -1, bool? value = null)
    {
        if (_stroke != null) End();
        _stroke = new(); _value = value; _only = onlyColor; _lastX = x; _lastY = y;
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

    /// <summary>Strich abschließen. Liefert die Zahl der geänderten Stiche.</summary>
    public int End()
    {
        if (_stroke is not { } cells) return 0;
        _stroke = null;
        if (cells.Count > 0) Commit(new Step(_value!.Value, cells));
        return cells.Count;
    }

    /// <summary>Angefangenen Strich verwerfen, z. B. wenn ein zweiter Finger dazukommt.</summary>
    public void Cancel()
    {
        if (_stroke is not { } cells) return;
        _stroke = null;
        foreach (int i in cells) Set(i, !_value!.Value);
    }

    public void Undo()
    {
        if (_stroke != null || _undo.Count == 0) return;
        var s = _undo[^1]; _undo.RemoveAt(_undo.Count - 1); _redo.Add(s);
        foreach (int i in s.Cells) Set(i, !s.Value);
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (_stroke != null || _redo.Count == 0) return;
        var s = _redo[^1]; _redo.RemoveAt(_redo.Count - 1); _undo.Add(s);
        foreach (int i in s.Cells) Set(i, s.Value);
        Changed?.Invoke();
    }

    /// <summary>Alle Haken entfernen; lässt sich rückgängig machen.</summary>
    public void Clear()
    {
        if (_stroke != null) End();
        var cells = Enumerable.Range(0, Pattern.Done.Length).Where(i => Pattern.Done[i]).ToList();
        if (cells.Count == 0) return;
        foreach (int i in cells) Set(i, false);
        Commit(new Step(false, cells));
    }

    private void Commit(Step s)
    {
        _undo.Add(s);
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        _redo.Clear();
        Changed?.Invoke();
    }

    private void Touch(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Pattern.Width || y >= Pattern.Height) return;
        int i = y * Pattern.Width + x;
        byte c = Pattern.Cells[i];
        if (c == Pattern.Empty || _only >= 0 && c != _only) return;
        _value ??= !Pattern.Done[i];
        if (Pattern.Done[i] == _value) return;
        Set(i, _value.Value);
        _stroke!.Add(i);
    }

    private void Set(int i, bool value)
    {
        if (Pattern.Done[i] == value) return;
        Pattern.Done[i] = value;
        int d = value ? 1 : -1;
        Done += d; _byColor[Pattern.Cells[i]] += d; Version++;
    }
}
