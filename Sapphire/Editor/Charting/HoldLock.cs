using System.Collections.Generic;

namespace Sapphire
{
    /* A tapped hold started as a chord (marker "fg=<fingers>" on its head) keeps that many of the keys
       down at its start until it ends. The game alone doesn't: it punishes a release only on a hold floor
       away from the next press, and its Die does nothing while the next tile is auto, where each tap
       waits. So a dropped finger is remembered, and kills on the next step the game takes it. */
    internal sealed class HoldLock
    {
        private List<InsertMarker> _holds = new List<InsertMarker>();
        private readonly List<object> _keys = new List<object>();
        private int _head = -1;
        private bool _broken, _done;

        internal void Load(List<InsertMarker> marks)
        {
            _holds = marks.FindAll(m => m.Fingers > 1);
            Reset();
        }

        internal void Reset() => _head = -1;

        internal InsertMarker At(int floor)
        {
            foreach (var m in _holds) if (floor >= m.Head && floor <= m.Head + m.Added) return m;
            return null;
        }

        // True, once a hold: a chord finger went up. start: the floor play began on. off: holds aren't
        // checked now. ending: the hold may be let go. canDie: the game's Die works on this floor.
        internal bool Step(int floor, int start, bool off, bool ending, bool canDie, List<object> held)
        {
            var at = At(floor);
            if (at == null) { Reset(); return false; }
            if (_head != at.Head)
            {
                _head = at.Head;
                _broken = false;
                _done = start >= at.Head;   // no chord was pressed
                _keys.Clear();
                _keys.AddRange(held);
            }
            if (off || ending && !_broken) _done = true;
            if (_done) return false;
            _keys.RemoveAll(k => !held.Contains(k));
            _broken |= _keys.Count < at.Fingers;
            return _done = _broken && canDie;
        }
    }
}
