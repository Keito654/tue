using Tue.Files;
using Tue.Text;

namespace Tue.App;

readonly record struct Place(string Path, Position At, EditorGroup Group);

/// <summary>The places where the user was, for going back and forward. One of them is the current place and follows the caret.</summary>
sealed class NavigationHistory
{
    const int Most = 500;
    /// <summary>As in VS Code, a move by fewer lines is not worth going back for.</summary>
    const int FarLines = 10;

    readonly List<Place> _places = [];
    int _current = -1;

    /// <param name="isJump">Whether to keep the place before, however near it is.</param>
    public void Visit(Place now, bool isJump = false)
    {
        if (_current >= 0 && _places[_current] is var here && here.Path == now.Path && here.Group == now.Group && (here == now || !isJump && Math.Abs(here.At.Line - now.At.Line) < FarLines))
        {
            _places[_current] = now;
            return;
        }
        _places.RemoveRange(_current + 1, _places.Count - _current - 1);
        _places.Add(now);
        if (_places.Count > Most) _places.RemoveAt(0);
        _current = _places.Count - 1;
    }

    /// <param name="isAway">Whether the user looks at something that has no place here, such as a terminal. The way back then leads to the current place.</param>
    /// <param name="open">Returns false for a place that cannot be shown or is where the user is. It is forgotten then.</param>
    public bool Step(int step, bool isAway, Func<Place, bool> open)
    {
        for (var at = isAway && step < 0 ? _current : _current + step; at >= 0 && at < _places.Count;)
        {
            if (open(_places[at])) { _current = at; return true; }
            _places.RemoveAt(at);
            if (at <= _current) _current--;
            if (step < 0) at--;
        }
        return false;
    }

    public void Follow(string path, TextChange change)
    {
        for (var i = 0; i < _places.Count; i++) if (_places[i].Path == path) _places[i] = _places[i] with { At = change.Map(_places[i].At) };
    }

    public void Rename(Func<string, string> newPathOf)
    {
        for (var i = 0; i < _places.Count; i++) _places[i] = _places[i] with { Path = newPathOf(_places[i].Path) };
    }
}
