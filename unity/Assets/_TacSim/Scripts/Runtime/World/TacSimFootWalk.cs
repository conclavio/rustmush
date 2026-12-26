using System;
using System.Collections.Generic;
using UnityEngine;

namespace TacSim.World
{
    internal enum FootWalkEnd { Arrived, Stuck, Refused }

    /// <summary>
    /// Walks the character along a route, room by room. It says which way to go in each frame, and no more: the body walks,
    /// and the server follows the body as it does when the player walks. It is never more than one room ahead.
    /// </summary>
    internal sealed class TacSimFootWalk
    {
        private const float ReachM = 0.35f;
        private const float ReachBehindDoorM = 0.2f;
        private const float RunFromM = 25f;
        private const float WalkLastM = 8f;
        private const float UnansweredStandSec = 0.5f;
        private const float RefusedSec = 3f;
        private const float StuckSec = 1.5f;
        private const float StuckM = 0.5f;

        private List<FootLeg> _legs = new List<FootLeg>();
        private string _goalRoom;
        private Vector3 _goal;
        private int _leg;
        private bool _crossing, _entered;
        /// <summary>The door behind the body that the server has not answered yet.</summary>
        private FootLeg? _unanswered;
        private float _unansweredSince;
        private float? _actSentAt;

        private List<Vector2> _way;
        private int _next;
        private Vector2 _wayFrom;
        private bool _planAgain;
        private bool? _runs;

        private Vector2? _aim;
        private float _nearestM, _nearerSince;
        private bool _triedAgain;

        public bool Active { get; private set; }
        /// <summary>The room that the server keeps shut.</summary>
        public string ShutRoom { get; private set; }
        /// <summary>The near side of the shut door. Null when an act of the server was to move the body: then it has not moved.</summary>
        public Vector3? StepBackTo { get; private set; }
        /// <summary>The room that the act which is out will lead to, or null.</summary>
        public string ActRoom => _actSentAt.HasValue ? _legs[_leg].To : null;

        /// <param name="unanswered">The door that the body has just gone through, when the server is still in the room behind it.</param>
        public void Start(List<FootLeg> legs, string goalRoom, Vector3 goalPos, FootLeg? unanswered, float now)
        {
            Stop();
            Active = true;
            _legs = legs;
            _goalRoom = goalRoom;
            _goal = goalPos;
            _unanswered = unanswered;
            _unansweredSince = now;
        }

        public void Stop()
        {
            Active = false;
            _leg = 0;
            _crossing = _entered = _planAgain = _triedAgain = false;
            _unanswered = null;
            _actSentAt = null;
            _way = null;
            _runs = null;
            _aim = null;
        }

        /// <summary>The view of the server arrived, and its people stand in the room now.</summary>
        public void PlanAgain() => _planAgain = true;

        /// <summary>The body is through a door, and the server has not answered that yet.</summary>
        public bool IsAheadOf(string serverRoom, string bodyRoom)
        {
            FootLeg? door = _unanswered ?? (_crossing && !_entered ? _legs[_leg] : (FootLeg?)null);
            return Active && door.HasValue && door.Value.From == serverRoom && door.Value.To == bodyRoom;
        }

        public (Vector3 dir, bool run, FootLeg? send, FootWalkEnd? end) Step(
            Vector3 pos, string bodyRoom, string serverRoom, float now, Func<string, Vector3, Vector3, List<Vector2>> pathIn)
        {
            if (_crossing && !_entered && bodyRoom == _legs[_leg].To) Enter(now);
            if (_unanswered.HasValue)
            {
                if (serverRoom == _unanswered.Value.To) _unanswered = null;
                else if (now - _unansweredSince >= RefusedSec) return Refused(_unanswered.Value, _unanswered.Value.Near);
                else if (now - _unansweredSince >= UnansweredStandSec) return Stand();
            }

            if (_actSentAt.HasValue)
            {
                if (serverRoom != _legs[_leg].To)
                    return now - _actSentAt.Value >= RefusedSec ? Refused(_legs[_leg], null) : Stand();
                _actSentAt = null;
                NextRoom();
            }

            var at = new Vector2(pos.x, pos.z);
            if (_crossing && IsReached(at, Flat(_legs[_leg].Near), Flat(_legs[_leg].Far), ReachBehindDoorM))
            {
                if (!_entered) Enter(now);
                NextRoom();
                return Step(pos, bodyRoom, serverRoom, now, pathIn);
            }
            if (!_crossing)
            {
                bool lastRoom = _leg == _legs.Count;
                if (_way == null || _planAgain)
                {
                    Vector3 to = lastRoom ? _goal : _legs[_leg].Near;
                    // Where no way is known it goes straight, and slides along what stands there.
                    _way = pathIn(lastRoom ? _goalRoom : _legs[_leg].From, pos, to) ?? new List<Vector2> { Flat(to) };
                    _next = 0;
                    _wayFrom = at;
                    _planAgain = false;
                    if (!_runs.HasValue) _runs = LeftM(at) > RunFromM;
                }
                while (_next < _way.Count && IsReached(at, _wayFrom, _way[_next], ReachM)) _wayFrom = _way[_next++];
                if (_next == _way.Count)
                {
                    if (lastRoom && serverRoom == _goalRoom) return End(FootWalkEnd.Arrived);
                    if (lastRoom || serverRoom != _legs[_leg].From) return Stand();
                    if (!_legs[_leg].OnFoot)
                    {
                        _actSentAt = now;
                        return (Vector3.zero, false, _legs[_leg], null);
                    }
                    _crossing = true;
                }
            }

            Vector2 aim = _crossing ? Flat(_legs[_leg].Far) : _way[_next];
            float awayM = Vector2.Distance(at, aim);
            if (_aim != aim || _nearestM - awayM >= StuckM) (_aim, _nearestM, _nearerSince) = (aim, awayM, now);
            else if (now - _nearerSince >= StuckSec)
            {
                if (_triedAgain) return End(FootWalkEnd.Stuck);
                if (_entered) NextRoom();
                _crossing = false;
                _way = null;
                _aim = null;
                _triedAgain = true;
                return Step(pos, bodyRoom, serverRoom, now, pathIn);
            }
            Vector2 dir = (aim - at).normalized;
            return (new Vector3(dir.x, 0f, dir.y), _runs == true && LeftM(at) > WalkLastM, null, null);
        }

        private void Enter(float now)
        {
            _entered = true;
            _unanswered = _legs[_leg];
            _unansweredSince = now;
        }

        private void NextRoom()
        {
            _leg++;
            _crossing = _entered = _triedAgain = false;
            _way = null;
        }

        private (Vector3, bool, FootLeg?, FootWalkEnd?) Stand()
        {
            _aim = null;
            return (Vector3.zero, false, null, null);
        }

        private (Vector3, bool, FootLeg?, FootWalkEnd?) End(FootWalkEnd end)
        {
            Stop();
            return (Vector3.zero, false, null, end);
        }

        private (Vector3, bool, FootLeg?, FootWalkEnd?) Refused(FootLeg door, Vector3? stepBackTo)
        {
            ShutRoom = door.To;
            StepBackTo = stepBackTo;
            return End(FootWalkEnd.Refused);
        }

        /// <summary>The body is there, or has passed it: at a low frame rate one step is longer than the reach.</summary>
        private static bool IsReached(Vector2 at, Vector2 from, Vector2 place, float reachM)
        {
            Vector2 line = place - from;
            return Vector2.Distance(at, place) <= reachM || (line.sqrMagnitude > 0f && Vector2.Dot(at - from, line) >= line.sqrMagnitude);
        }

        /// <summary>How far it is still to walk, up to the next act of the server.</summary>
        private float LeftM(Vector2 at)
        {
            float left = 0f;
            int leg = _leg;
            if (_crossing)
            {
                left += Vector2.Distance(at, Flat(_legs[leg].Far));
                at = Flat(_legs[leg++].Far);
            }
            else
            {
                for (int i = _next; i < _way.Count; i++)
                {
                    left += Vector2.Distance(at, _way[i]);
                    at = _way[i];
                }
            }
            for (; leg < _legs.Count; leg++)
            {
                if (leg > _leg) left += Vector2.Distance(at, Flat(_legs[leg].Near));
                if (!_legs[leg].OnFoot) return left;
                left += Vector2.Distance(Flat(_legs[leg].Near), Flat(_legs[leg].Far));
                at = Flat(_legs[leg].Far);
            }
            return _leg == _legs.Count ? left : left + Vector2.Distance(at, Flat(_goal));
        }

        private static Vector2 Flat(Vector3 place) => new Vector2(place.x, place.z);
    }
}
