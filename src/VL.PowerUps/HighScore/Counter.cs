using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using VL.Core;
using VL.Lang;
using VL.Model;
using VL.PowerUps.Core;

namespace VL.PowerUps.HighScore;

/// <summary>
/// Counts while one patches, also when the window is closed. So it does as little as possible: it adds up numbers when the mouse moves,
/// compares two of them per frame, and looks at an edit only after vvvv reported it, on another thread.
/// </summary>
sealed class Counter : IMessageFilter, IDisposable
{
    const double MillimetersPerUnit = 25.4 / 96, MillimetersPerNotch = 100 * MillimetersPerUnit; // a notch scrolls about this far on a page
    static readonly TimeSpan s_saveEvery = TimeSpan.FromMinutes(1), s_lookEvery = TimeSpan.FromSeconds(3);

    readonly object _lock = new();
    Scores _pending = new(); // not in the file yet
    Scores _saved = new();
    Task _saving = Task.CompletedTask;
    bool _isLoaded;

    VLSession? _session;
    Task _work = Task.CompletedTask; // edits, one after the other
    Solution? _solution;
    readonly HashSet<ElementId> _deleted = new();
    readonly Dictionary<ElementId, int> _moves = new();
    ElementId? _lastMoved;
    long _lastMove;
    int _updates, _flawless, _rewind, _version;

    nint _window;
    int _x, _y;
    long _lastStep;
    double _millimetersPerPixel;
    double _mouse, _scroll, _pan; // since the last look

    ElementId? _canvas;
    float _zoom, _cameraX, _cameraY;
    int _calmFrames;

    object? _messages;
    int _errors = int.MaxValue;
    internal static readonly Func<object, Form?>? s_getBrowser = BrowserGetter();
    bool _wasBrowsing;
    int _updatesAtOpen;
    long _browserClosed;
    long _nextLook, _nextSave;

    public Counter()
    {
        if (IsOn && PowerUpInfo.HighScore.IsOn) Apply(true);
    }

    public static bool IsOn => Options.Counting.IsOn;
    bool _isRunning;
    /// <summary>Changes with each count that shows.</summary>
    public int Version => Volatile.Read(ref _version);
    /// <summary>Achievements that nobody has told about yet.</summary>
    public Queue<Achievement> Unlocked { get; } = new();
    /// <summary>How many edits in a row brought no new error.</summary>
    public int Flawless => _flawless;

    void Apply(bool isRunning)
    {
        if (isRunning == _isRunning) return;
        _isRunning = isRunning;
        if (isRunning) Start();
        else Stop();
        Interlocked.Increment(ref _version);
    }

    void Start()
    {
        Application.AddMessageFilter(this);
        _solution = null;
        _window = 0;
        _canvas = null;
    }

    void Stop()
    {
        Application.RemoveMessageFilter(this);
        if (_session != null) _session.SolutionUpdated -= OnEdit;
        _session = null;
    }

    /// <summary>A copy of everything so far.</summary>
    public Scores All
    {
        get
        {
            lock (_lock)
            {
                var all = new Scores();
                all.Add(_saved);
                all.Add(_pending);
                return all;
            }
        }
    }

    static string Today => Scores.DayOf(DateTime.Now);

    /// <summary>Each frame of the editor.</summary>
    /// <param name="isWanted">The power-up isn't switched off.</param>
    public void Tick(bool isWanted)
    {
        Apply(isWanted && IsOn);
        if (!_isRunning) return;
        if (_session == null && VLSession.Instance is { } session)
        {
            _session = session;
            _solution = session.CurrentSolution;
            session.SolutionUpdated += OnEdit;
        }
        WatchView();
        WatchBrowser();
        var now = Stopwatch.GetTimestamp();
        if (now < _nextLook) return;
        _nextLook = now + (long)(s_lookEvery.TotalSeconds * Stopwatch.Frequency);
        Look(now);
    }

    void Look(long now)
    {
        if (!_isLoaded)
        {
            _isLoaded = true;
            _nextSave = now + (long)(s_saveEvery.TotalSeconds * Stopwatch.Frequency);
            Save(new Scores()); // reads what there is
        }
        // The compiler answers a little after an edit
        if (_session?.LatestMessagesFromCompiler.Value is { } messages && !ReferenceEquals(messages, _messages))
        {
            _messages = messages;
            var errors = messages.Count(m => m.Severity == MessageSeverity.Error);
            if (errors > _errors) Interlocked.Exchange(ref _flawless, 0);
            _errors = errors;
        }
        lock (_lock)
        {
            Take(ref _mouse, Stat.Mouse);
            Take(ref _scroll, Stat.Scroll);
            Take(ref _pan, Stat.Pan);
            if (_pending.Days.Count == 0 && _pending.Bests.Count == 0) return;
        }
        if (_saving.IsCompleted)
        {
            var all = All;
            foreach (var achievement in Achievement.All)
                if (!all.Achieved.ContainsKey(achievement.Id) && achievement.Progress(all) >= 1)
                    {
                    lock (_lock) _pending.Achieved[achievement.Id] = Today;
                    Interlocked.Increment(ref _version);
                    Unlocked.Enqueue(achievement);
                }
        }
        if (now < _nextSave || !_saving.IsCompleted) return;
        _nextSave = now + (long)(s_saveEvery.TotalSeconds * Stopwatch.Frequency);
        SavePending();

        void Take(ref double amount, Stat stat)
        {
            if (amount == 0) return;
            _pending.Count(Today, stat, amount);
            amount = 0;
            Interlocked.Increment(ref _version);
        }
    }

    void SavePending()
    {
        Scores share;
        lock (_lock)
        {
            if (_pending.Days.Count + _pending.Bests.Count + _pending.Achieved.Count == 0) return;
            share = _pending;
            _pending = new();
            _saved.Add(share); // so nothing is missing in between
        }
        Save(share);
    }

    void Save(Scores share) => _saving = Task.Run(() =>
    {
        try
        {
            // The first time only what's there is of interest
            var all = share.Days.Count + share.Bests.Count + share.Achieved.Count == 0 ? Scores.Load() : Scores.AddToFile(share);
            lock (_lock) _saved = all;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lock (_lock)
            {
                // Next time. It stays visible until then.
                _pending.Add(share);
                _saved = Without(share);
            }
        }
        Interlocked.Increment(ref _version);
    });

    /// <summary>The file as it was, or nothing if it can't be read now.</summary>
    static Scores Without(Scores share)
    {
        try { return Scores.Load(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    public void StartOver()
    {
        _saving.Wait(2000);
        lock (_lock)
        {
            Scores.Clear();
            _pending = new();
            _saved = new();
            _mouse = _scroll = _pan = 0;
            _flawless = _rewind = 0;
            _moves.Clear();
        }
        Interlocked.Increment(ref _version);
    }

    // ---- Mouse and keys

    public bool PreFilterMessage(ref System.Windows.Forms.Message m)
    {
        const int WM_KEYDOWN = 0x100, WM_MOUSEMOVE = 0x200, WM_MOUSEWHEEL = 0x20A;
        if (m.Msg == WM_MOUSEMOVE)
        {
            var place = (int)(long)m.LParam;
            var (x, y) = ((short)place, (short)(place >> 16));
            var time = Environment.TickCount64;
            if (m.HWnd == _window)
            {
                double dx = x - _x, dy = y - _y, step = Math.Sqrt(dx * dx + dy * dy);
                // A jump after a pause: it was somewhere else in between
                if (step < 60 || time - _lastStep < 250) _mouse += step * _millimetersPerPixel;
            }
            else
            {
                _window = m.HWnd;
                _millimetersPerPixel = 25.4 / Math.Max(96, GetDpiForWindow(_window));
            }
            (_x, _y, _lastStep) = (x, y, time);
        }
        else if (m.Msg == WM_MOUSEWHEEL) _scroll += Math.Abs((short)((long)m.WParam >> 16)) / 120.0 * MillimetersPerNotch;
        else if (m.Msg == WM_KEYDOWN && (Keys)(int)(long)m.WParam == Keys.Z && Control.ModifierKeys == Keys.Control) Undo(m.HWnd);
        return false; // it only watches
    }

    [DllImport("user32.dll")] static extern int GetDpiForWindow(nint window);

    void Undo(nint window)
    {
        if (_session == null || ActivePatch.Current is not { } patch || patch.Control.Handle != window || !_session.CanUndo(patch.Canvas)) return;
        lock (_lock)
        {
            _pending.Count(Today, Stat.Undos);
            _pending.Try(Best.Rewind, ++_rewind, null, Today);
        }
        Interlocked.Increment(ref _version);
    }

    // ---- Once per frame

    void WatchView()
    {
        if (ActivePatch.Current is not { } patch)
        {
            _canvas = null;
            return;
        }
        var camera = patch.View.Camera;
        var (x, y, zoom) = (camera.OffsetX, camera.OffsetY, patch.View.ZoomFactor);
        if (_canvas is not { } canvas || !canvas.Equals(patch.Canvas.Identity))
        {
            _canvas = patch.Canvas.Identity;
            _calmFrames = 15; // vvvv still looks for the right place
        }
        else if (_calmFrames > 0) _calmFrames--;
        else if (zoom == _zoom && (x != _cameraX || y != _cameraY)) _pan += Math.Sqrt((x - _cameraX) * (x - _cameraX) + (y - _cameraY) * (y - _cameraY)) * MillimetersPerUnit;
        (_cameraX, _cameraY, _zoom) = (x, y, zoom);
    }

    /// <summary>Whether the node browser was opened and nothing came of it.</summary>
    void WatchBrowser()
    {
        var isBrowsing = s_getBrowser != null && ActivePatch.CurrentView is { } view && s_getBrowser(view) is { IsDisposed: false, Visible: true };
        if (isBrowsing != _wasBrowsing)
        {
            _wasBrowsing = isBrowsing;
            if (isBrowsing) _updatesAtOpen = Volatile.Read(ref _updates);
            _browserClosed = isBrowsing ? 0 : Stopwatch.GetTimestamp();
        }
        if (_browserClosed == 0 || Stopwatch.GetElapsedTime(_browserClosed).TotalSeconds < 1) return; // a choice arrives a moment later
        _browserClosed = 0;
        if (Volatile.Read(ref _updates) != _updatesAtOpen) return;
        lock (_lock) _pending.Count(Today, Stat.Hesitations);
        Interlocked.Increment(ref _version);
    }

    internal static Func<object, Form?>? BrowserGetter()
    {
        const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        try
        {
            // It belongs to the view of the patch, or to what draws in there
            if (ActivePatch.ViewType is not { } type) return null;
            var parameter = Expression.Parameter(typeof(object));
            var member = type.GetMember("NodeBrowser", MemberTypes.Property | MemberTypes.Field, any).FirstOrDefault();
            if (member == null) return null;
            var isStatic = member is FieldInfo { IsStatic: true } || member is PropertyInfo property && property.GetMethod!.IsStatic;
            var instance = isStatic ? null : Expression.Convert(parameter, type);
            return Expression.Lambda<Func<object, Form?>>(Expression.TypeAs(Expression.MakeMemberAccess(instance, member), typeof(Form)), parameter).Compile();
        }
        catch (Exception)
        {
            return null; // another vvvv version: this one thing isn't counted then
        }
    }

    // ---- Edits

    Task OnEdit(object? sender, SolutionUpdateEventArgs args)
    {
        var (solution, kind, time) = (args.Solution, args.Kind, DateTime.Now);
        var isEdit = kind.HasFlag(SolutionUpdateKind.AddToHistory);
        if (isEdit) Interlocked.Increment(ref _updates);
        lock (_lock) _work = _work.ContinueWith(_ =>
        {
            var before = _solution;
            _solution = solution;
            if (before == null || ReferenceEquals(before, solution)) return;
            try
            {
                Count(Edits.Between(before, solution), isEdit, time);
            }
            catch (Exception e)
            {
                Trace.TraceError($"VL.PowerUps, High Score: {e}");
            }
        }, TaskScheduler.Default);
        return Task.CompletedTask;
    }

    void Count(Edits edits, bool isEdit, DateTime time)
    {
        if (!edits.Any) return;
        var day = Scores.DayOf(time);
        lock (_lock)
        {
            if (!isEdit)
            {
                // Follow-ups of an edit, and undo. A node that was deleted and is here again was brought back.
                foreach (var node in edits.Placed)
                    if (_deleted.Remove(node.Identity)) _pending.Count(day, Stat.BroughtBack);
                Interlocked.Increment(ref _version);
                return;
            }
            _rewind = 0;
            _pending.Count(day, Stat.Edits);
            _pending.Try(Best.Flawless, Interlocked.Increment(ref _flawless), null, day);
            if (time.Hour is 3 or 4) _pending.Try(Best.Night, 1, null, day);
            if (time.Hour is 5 or 6) _pending.Try(Best.Dawn, 1, null, day);

            if (edits.Pads > 0) _pending.Count(day, Stat.Pads, edits.Pads);
            foreach (var node in edits.Placed)
            {
                _pending.Count(day, Stat.Nodes);
                if (!node.IsAnyDefinition) CountName(_pending.Placed, node);
            }
            foreach (var node in edits.Deleted)
            {
                _pending.Count(day, Stat.Deleted);
                if (_deleted.Count > 5000) _deleted.Clear();
                _deleted.Add(node.Identity);
                if (!node.IsAnyDefinition) CountName(_pending.Deleted, node);
            }
            foreach (var length in edits.Links)
            {
                _pending.Count(day, Stat.Links);
                _pending.Count(day, Stat.LinkLength, length * MillimetersPerUnit);
                _pending.Try(Best.Link, length * MillimetersPerUnit, null, day);
            }
            if (edits.Moved is [var moved])
            {
                // One drag can be several edits
                var isSameDrag = _lastMoved is { } last && last.Equals(moved.Identity) && Stopwatch.GetElapsedTime(_lastMove).TotalSeconds < 0.7;
                (_lastMoved, _lastMove) = (moved.Identity, Stopwatch.GetTimestamp());
                if (!isSameDrag)
                {
                    if (_moves.Count > 5000) _moves.Clear();
                    _pending.Try(Best.Moves, _moves[moved.Identity] = _moves.GetValueOrDefault(moved.Identity) + 1, moved.Name.ToString(), day);
                }
            }
        }
        Interlocked.Increment(ref _version);

        static void CountName(Dictionary<string, int> names, Node node)
        {
            if (node.Name.ToString() is { Length: > 0 } name) names[name] = names.GetValueOrDefault(name) + 1;
        }
    }

    public void Dispose()
    {
        if (_isRunning)
        {
            Stop();
            Look(Stopwatch.GetTimestamp());
        }
        _saving.Wait(2000);
        SavePending();
        _saving.Wait(2000); // vvvv is closing
    }
}
