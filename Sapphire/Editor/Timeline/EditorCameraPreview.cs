using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ADOFAI;
using DG.Tweening;
using UnityEngine;

namespace Sapphire
{
    /* Plays MoveCamera keyframes on the editor's real camera, outside play mode, through the
       game's own ffxCameraPlus: one is built the way scrController.MoveCameraToObject builds one
       (new, no GameObject, ForceUpdateCamParent) and refilled per keyframe the way scnGame.ApplyEvent
       fills one (floor, crotchet = 60 / (bpm × pitch × speed), Decode). The level settings' camera
       and every keyframe before the first one played are fired first and snapped to their end, like
       play's scrub, so relativeTo chains land where play puts them.
       Every field those effects write (camParent, the camera's local position/rotation, scrCamera's
       follow and zoom state, scrVfxPlus.camAngle, the ortho size) is snapshotted first and put back
       by Stop. scrCamera.Update is paused meanwhile (skipUpdate: in the editor it would fight the
       effects) and its two jobs are done here: UpdateSize each frame for zoom, and the player follow —
       the "ball" is the floor the level has reached by then, and the camera slides to it over a beat. */
    internal static class EditorCameraPreview
    {
        private const float LeadIn = 0.35f, Hold = 1.2f, MinStep = 0.05f;

        private struct Step { public LevelEvent E; public int Floor, Order; public float At; }

        private static readonly List<Step> _steps = new List<Step>();
        private static bool _active, _gaps;
        internal static bool Active => _active;
        private static int _next, _last;
        private static float _t0, _songT0, _stepEnd, _tweenEnd;
        private static float _bpm = 100f, _pitch = 1f;
        private static ffxCameraPlus _fx;
        private static MethodInfo _tweens;   // ffxPlusBase.eventTweens is protected
        private static AudioSource _song;

        // player follow: the floor the camera follows and its slide toward it
        private static int _ball, _ballNext;
        private static Vector2 _followFrom;
        private static float _followT0, _followDur;

        private static scrCamera _cam; private static Camera _camObj; private static scrVfxPlus _vfx;
        private static Transform _camT, _parentT;
        private static Vector3 _sParent, _sLocal; private static Quaternion _sRot;
        private static float _sSize, _sZoom, _sUser, _sAngle, _sTimer;
        private static bool _sEnabled, _sFollow, _sSkip, _sLegacy;
        private static Vector2 _sLastRel;
        private static CamMovementType _sLastType; private static int _sLastTile;

        // By name: 2.x has these positions as Vector3 and neither furthestPlanet nor skipUpdate.
        private static readonly FieldInfo[] Loose = System.Array.ConvertAll(new[] { "frompos", "pos", "topos", "furthestPlanet" }, n => typeof(scrCamera).GetField(n));
        private static readonly object[] _sLoose = new object[Loose.Length];
        private static readonly FieldInfo _skipField = typeof(scrCamera).GetField("skipUpdate");
        // 2.x's camera doesn't update in the paused editor, so there is nothing to hold back.
        private static bool Skip
        {
            get => _skipField != null && (bool)_skipField.GetValue(_cam);
            set { _skipField?.SetValue(_cam, value); }
        }

        internal static bool Playing => _active;
        // The keyframe fired last, for the camera card.
        internal static LevelEvent Current { get; private set; }

        // from = the keyframe to start at (null = the first); toEnd plays on to the last one;
        // audio plays the song alongside (which puts the keyframes on song time).
        internal static void Play(LevelEvent from, bool toEnd, bool gaps, bool audio)
        {
            Stop();
            if (!GameCompat.EffectsReady) return;
            try { Begin(from, toEnd, gaps, audio); }
            catch (Exception ex) { SapphireLog.Log("CameraPreview: start failed: " + ex); Stop(); }
        }

        internal static void Tick()
        {
            if (!_active) return;
            scnEditor ed = null;
            try { ed = scnEditor.instance; } catch { }
            if (ed == null || ed.playMode || _camT == null || Input.GetKeyDown(KeyCode.Escape)) { Stop(); return; }
            try { Advance(ed.floors); }
            catch (Exception ex) { SapphireLog.Log("CameraPreview: " + ex); Stop(); }
        }

        internal static void Stop()
        {
            if (!_active) return;
            _active = false;
            Current = null;
            _songPending = false;
            try { if (_song != null) _song.Stop(); } catch { }
            bool play = false;
            try { var ed = scnEditor.instance; play = ed != null && ed.playMode; } catch { }
            try
            {
                // In play the camera tweens are the game's own and it has set the camera up itself.
                if (play) { if (_cam != null) Skip = _sSkip; }
                else { KillTweens(); Put(); }
            }
            catch (Exception ex) { SapphireLog.Log("CameraPreview: restore failed: " + ex); }
        }

        private static void Begin(LevelEvent from, bool toEnd, bool gaps, bool audio)
        {
            var ed = scnEditor.instance;
            var floors = ed != null ? ed.floors : null;
            var ld = scnGame.instance != null ? scnGame.instance.levelData : null;
            _cam = GameCompat.Camera; _vfx = scrVfxPlus.instance;
            if (ed == null || ed.playMode || floors == null || floors.Count == 0 || ld == null || _cam == null || _vfx == null) return;
            _camObj = _cam.camobj; _camT = _cam.transform; _parentT = _camT.parent;
            if (_camObj == null || _parentT == null) return;

            _bpm = ld.bpm > 1f ? ld.bpm : 100f;
            _pitch = ld.pitch > 0 ? ld.pitch / 100f : 1f;
            try { if (ADOBase.lm != null) ADOBase.lm.CalculateFloorEntryTimes(); } catch { }
            _steps.Clear();
            foreach (var e in ed.events)
            {
                if (e == null || e.eventType != LevelEventType.MoveCamera || !e.active) continue;
                int f = Mathf.Clamp(e.floor, 0, floors.Count - 1);
                float ang = 0f;
                try { if (e.HasKey("angleOffset")) ang = Convert.ToSingle(e["angleOffset"]); } catch { }
                // ffxPlusBase.SetStartTime, in real seconds at the level's pitch
                float at = ((float)floors[f].entryTime + ang / 180f * Spb(floors[f])) / _pitch;
                _steps.Add(new Step { E = e, Floor = f, At = at, Order = _steps.Count });
            }
            if (_steps.Count == 0) return;
            _steps.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Order.CompareTo(b.Order));
            int first = from == null ? 0 : _steps.FindIndex(s => s.E == from);
            if (first < 0) return;
            _last = toEnd ? _steps.Count - 1 : first;
            _gaps = (gaps || audio) && toEnd;   // the music only lines up on song time

            Take();
            _active = true;   // from here on Stop puts the camera back

            // Unity's == says a new'd MonoBehaviour is null; it still works, as the game relies on.
            if (ReferenceEquals(_fx, null)) _fx = new ffxCameraPlus();
            _fx.ForceUpdateCamParent();

            // The camera as play starts it (scnGame.Play, ResetScene), then the level settings' camera.
            Skip = true;
            _cam.userSizeMultiplier = 1f;
            ffxCameraPlus.legacyRelativeTo = ld.legacyCamRelativeTo;
            _vfx.camAngle = 0f;
            _parentT.position = Vector3.zero;
            _cam.followMode = true;
            _cam.zoomSize = 1f;
            _cam.lastEventRelativePosition = Vector2.zero;
            _cam.lastTileCamFloor = -1;
            _cam.lastUsedMovementType = CamMovementType.Player;
            Ball(floors, 0, true);
            LevelStart(floors, ld);
            for (int i = 0; i < first; i++) Fire(floors, i, true);
            Ball(floors, _steps[first].Floor, true);

            Current = _steps[first].E;
            _next = first;
            _songT0 = _steps[first].At;
            _ballNext = _steps[first].Floor + 1;
            _t0 = Time.unscaledTime + LeadIn;   // a beat on the starting framing first
            _stepEnd = _t0;
            _tweenEnd = _t0;
            _cam.UpdateSize();
            if (audio) StartSong(ld, _songT0 - LeadIn);   // the lead-in is heard too
        }

        /* The song from preview time t (real seconds at the level's pitch) on a source of our own:
           the conductor's stays the game's. Our decoded copy when the Audio window made one, else
           the conductor's clip; the level's volume as SetupConductorWithLevelData sets it, and the
           conductor's mixer group so the game's music volume applies. File time = chart time +
           SongShift. */
        private static void StartSong(LevelData ld, float t)
        {
            var cond = scrConductor.instance;
            var clip = AudioAnalysis.PlayableClip();
            if (clip == null && cond != null && cond.song != null) clip = cond.song.clip;
            if (clip == null) { SapphireLog.Log("CameraPreview: no song loaded, playing without audio"); return; }
            if (_song == null)   // Unity's null: the source can go with a scene
            {
                var go = new GameObject("SapphireCameraPreviewSong");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _song = go.AddComponent<AudioSource>();
                _song.playOnAwake = false;
                _song.loop = false;
            }
            // The game pauses the listener on scrub and pause; the preview must not inherit that.
            _song.ignoreListenerPause = true;
            _song.clip = clip;
            _song.pitch = _pitch;
            _song.volume = ld.volume * 0.01f;
            if (cond != null && cond.song != null) _song.outputAudioMixerGroup = cond.song.outputAudioMixerGroup;
            double fileT = t * _pitch + AudioAnalysis.SongShift(ld);
            if (fileT >= clip.length) return;
            _songFile0 = Time.unscaledTime - (float)(fileT / _pitch);   // the real time file time 0 falls on
            if (fileT >= 0.0) { _song.time = (float)fileT; _song.Play(); }
            else _songPending = true;   // the song starts after the preview does: TickSong starts it
        }

        /* PlayScheduled started the song at once here (logged: 0.47 s into the file half a second
           after a start scheduled 0.32 s out), putting the audio ahead of the camera. A song that
           begins after the preview does starts on the preview's own clock instead, any frame of
           lateness skipped into the file. */
        private static bool _songPending;
        private static float _songFile0;

        private static void TickSong()
        {
            if (_song == null || _song.clip == null) return;
            float now = Time.unscaledTime;
            if (_songPending && now >= _songFile0)
            {
                _songPending = false;
                _song.time = Mathf.Min((now - _songFile0) * _pitch, _song.clip.length - 0.01f);
                _song.Play();
            }
        }

        private static void Advance(List<scrFloor> floors)
        {
            TickSong();
            float now = Time.unscaledTime;
            if (now >= _t0)
            {
                // Gaps: each keyframe at its real song time (a later one cuts a running tween short, as in
                // play). Off: back to back, each after the one before has finished.
                while (_next <= _last && (_gaps ? _steps[_next].At - _songT0 <= now - _t0 : now >= _stepEnd))
                {
                    Current = _steps[_next].E;
                    Fire(floors, _next, false);
                    _stepEnd = now + Mathf.Max(MinStep, _fx.duration);
                    _tweenEnd = Mathf.Max(_tweenEnd, _stepEnd);
                    _next++;
                }
                if (_gaps)   // the ball walks on between keyframes
                {
                    float songT = _songT0 + (now - _t0);
                    int b = _ball;
                    while (_ballNext < floors.Count && floors[_ballNext].entryTime / _pitch <= songT) b = _ballNext++;
                    if (b != _ball) Ball(floors, b, false);
                }
            }
            if (_cam.followMode)
            {
                float k = _followDur > 0f ? Mathf.Clamp01((now - _followT0) / _followDur) : 1f;
                SetLocal(Vector2.Lerp(_followFrom, FloorPos(floors, _ball), k));
            }
            _cam.UpdateSize();   // the zoom tween only writes zoomSize
            if (_next > _last && now >= _tweenEnd + Hold) Stop();
        }

        // The level settings' camera: a 0-duration effect on floor 0 (scnGame.ApplyEventsToFloors).
        private static void LevelStart(List<scrFloor> floors, LevelData ld)
        {
            Place(floors, 0);
            _fx.duration = 0f;
            _fx.ease = Ease.Linear;
            _fx.targetPos = ld.camPosition * GameCompat.TileSize;
            _fx.targetRot = ld.camRotation;
            _fx.targetZoom = ld.camZoom / 100f;
            _fx.movementType = ld.camRelativeTo;
            _fx.positionUsed = _fx.rotationUsed = _fx.zoomUsed = _fx.movementTypeUsed = true;
            Start(true);
        }

        private static void Fire(List<scrFloor> floors, int i, bool instant)
        {
            var s = _steps[i];
            try
            {
                Place(floors, s.Floor);
                _fx.crotchet = Spb(floors[s.Floor]) / _pitch;
                _fx.sourceLevelEvent = s.E;
                _fx.Decode(s.E);   // the game's own parse: offset × tile size, NaN halves, flags, beats → seconds
                // The ball is on the keyframe's tile when it fires; with gaps Advance walks it instead.
                if (instant || !_gaps) Ball(floors, s.Floor, instant);
                var type = _fx.movementTypeUsed ? _fx.movementType : _cam.lastUsedMovementType;
                if (type == CamMovementType.Player && !_cam.followMode) Refollow(floors);
                Start(instant);
            }
            catch (Exception ex) { SapphireLog.Log("CameraPreview: keyframe on #" + s.Floor + ": " + ex.Message); }
        }

        private static void Place(List<scrFloor> floors, int f)
        {
            _fx.floor = floors[f];
            _fx.floorID = f;
            _fx.floors = floors;
            _fx.floorPos = floors[f].transform.position;   // Awake sets this; a new'd effect has none
        }

        // Pre-rolled effects snap to their end; played ones run on unscaled time (the editor may
        // not run the game clock).
        private static void Start(bool instant)
        {
            GameCompat.StartEffect(_fx);
            foreach (var t in Tweens())
            {
                if (instant) t.Complete();
                else t.SetUpdate(true);
            }
        }

        private static List<Tween> Tweens()
        {
            var r = new List<Tween>();
            if (_tweens == null)
                _tweens = typeof(ffxPlusBase).GetProperty("eventTweens", BindingFlags.NonPublic | BindingFlags.Instance)?.GetGetMethod(true);
            if (_tweens == null || ReferenceEquals(_fx, null) || !(_tweens.Invoke(_fx, null) is IEnumerable list)) return r;
            foreach (var o in list) if (o is Tween t && t.active) r.Add(t);
            return r;
        }

        private static void KillTweens() { foreach (var t in Tweens()) t.Kill(); }

        // Free → player mode, as ffxCameraPlus does it with the real ball: the view stays put, the
        // camera's local position becomes the ball and camParent takes the rest.
        private static void Refollow(List<scrFloor> floors)
        {
            Vector2 world = _camT.position, b = FloorPos(floors, _ball);
            _parentT.position = new Vector3(world.x - b.x, world.y - b.y, _parentT.position.z);
            _cam.followMode = true;
            SetLocal(b);
            _followFrom = b; _followDur = 0f;
        }

        private static void Ball(List<scrFloor> floors, int f, bool snap)
        {
            if (f == _ball && !snap) return;
            _ball = f;
            _followFrom = _camT.localPosition;
            _followT0 = Time.unscaledTime;
            _followDur = snap ? 0f : Spb(floors[f]) / _pitch;
            if (snap && _cam.followMode) SetLocal(FloorPos(floors, f));
        }

        private static void SetLocal(Vector2 p)
        {
            var l = _camT.localPosition;
            _camT.localPosition = new Vector3(p.x, p.y, l.z);
        }

        private static Vector2 FloorPos(List<scrFloor> floors, int f) =>
            f >= 0 && f < floors.Count && floors[f] != null ? (Vector2)floors[f].transform.position : Vector2.zero;

        private static float Spb(scrFloor f) => 60f / (_bpm * (f != null && f.speed > 0f ? f.speed : 1f));

        private static void Take()
        {
            _sParent = _parentT.position; _sLocal = _camT.localPosition; _sRot = _camT.localRotation;
            _sSize = _camObj.orthographicSize; _sEnabled = _camObj.enabled;
            _sZoom = _cam.zoomSize; _sUser = _cam.userSizeMultiplier;
            _sFollow = _cam.followMode; _sSkip = Skip;
            for (int i = 0; i < Loose.Length; i++) _sLoose[i] = Loose[i]?.GetValue(_cam);
            _sTimer = _cam.timer;
            _sLastRel = _cam.lastEventRelativePosition; _sLastType = _cam.lastUsedMovementType;
            _sLastTile = _cam.lastTileCamFloor;
            _sAngle = _vfx.camAngle; _sLegacy = ffxCameraPlus.legacyRelativeTo;
        }

        private static void Put()
        {
            ffxCameraPlus.legacyRelativeTo = _sLegacy;
            if (_camT == null || _parentT == null || _cam == null) return;   // the scene went with the editor
            if (_vfx != null) _vfx.camAngle = _sAngle;   // its setter turns the camera; the rotation goes back next
            _camT.localRotation = _sRot;
            _parentT.position = _sParent;
            _camT.localPosition = _sLocal;
            _cam.zoomSize = _sZoom; _cam.userSizeMultiplier = _sUser;
            _cam.followMode = _sFollow; Skip = _sSkip;
            for (int i = 0; i < Loose.Length; i++) Loose[i]?.SetValue(_cam, _sLoose[i]);
            _cam.timer = _sTimer;
            _cam.lastEventRelativePosition = _sLastRel; _cam.lastUsedMovementType = _sLastType;
            _cam.lastTileCamFloor = _sLastTile;
            if (_camObj != null) { _camObj.enabled = _sEnabled; _camObj.orthographicSize = _sSize; }
        }
    }
}
