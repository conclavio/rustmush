using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>How the look of the player stands. What may be pressed goes by it.</summary>
    internal enum TacSimLookStand
    {
        /// <summary>The server has not said yet whether it holds a look.</summary>
        NotTold,
        /// <summary>It holds none, and the player has picked nothing new.</summary>
        None,
        /// <summary>It holds the look that stands here.</summary>
        Saved,
        /// <summary>The player has picked something that is not saved.</summary>
        Changed,
        /// <summary>It went out, and the server has not answered.</summary>
        Sent,
        /// <summary>The server has refused it, and the player has picked nothing since.</summary>
        Refused
    }

    /// <summary>What a look is made of, in the order in which a window has it.</summary>
    internal enum TacSimLookPart { Body, Face, Hair, Bangs, Eyes, HairColor, Tips, Outfit, Gear, Suit, Trim }

    /// <summary>
    /// The look of the player: the one that is picked here, the one that the server holds, and what is on its way. It belongs to the client and not to a
    /// window, since the login picks a look too, and the server tells of one without a question. It sends nothing. Pure, but for its events.
    /// </summary>
    internal sealed class TacSimLookDraft
    {
        private TacSimAvatarProfile _draft = TacSimAvatarProfile.CreateDefault(), _kept = TacSimAvatarProfile.CreateDefault(), _keptBefore;
        /// <summary>What the server holds or was sent, as far as this client knows, and empty while <see cref="_kept"/> was only picked here.</summary>
        private string _wire = string.Empty, _wireBefore;
        private bool _isOpen, _isRemoval, _isPressed;
        private float? _sentAt;

        /// <summary>The look that is picked, which is shown on the player. Nobody else writes in it; clone it to keep it.</summary>
        internal TacSimAvatarProfile Draft => _draft;
        /// <summary>The one that <see cref="Undo"/> goes back to: the saved look, and without one that which stood here before the player picked.</summary>
        internal TacSimAvatarProfile Kept => _kept;
        /// <summary>What the server holds, in its own words alone, and null for none. Whether it has said so is <see cref="IsTold"/>.</summary>
        internal TacSimAvatarProfile Saved { get; private set; }
        internal bool IsTold { get; private set; }
        /// <summary>A look or its removal went out, and the server has not said yet that it is done. It can refuse.</summary>
        internal bool IsSent { get; private set; }
        /// <summary>What is on its way is the removal of the saved look.</summary>
        internal bool IsRemovalOut => IsSent && _isRemoval;
        /// <summary>The server has refused what went out last.</summary>
        internal bool IsRefused { get; private set; }

        /// <summary>The player has picked something since the last look was kept.</summary>
        internal bool IsChanged => !IsSame(_draft, _kept);
        /// <summary>The player is in the middle of it: no answer of the server takes the picked look away then.</summary>
        internal bool IsInHand => _isOpen && IsChanged;
        /// <summary>The kept look was picked here, and the server neither holds it nor was sent it.</summary>
        internal bool IsUnsent => _kept.ToWireSpec() != _wire;

        internal TacSimLookStand Stand => IsRefused ? TacSimLookStand.Refused : Rests;
        /// <summary>The same without the refusal, which changes nothing of what the server holds: what can be pressed after it goes by this.</summary>
        internal TacSimLookStand Rests =>
            IsSent && !IsChanged ? TacSimLookStand.Sent
            : !IsTold ? TacSimLookStand.NotTold
            : Saved == null ? IsChanged ? TacSimLookStand.Changed : TacSimLookStand.None
            : IsSame(_draft, Saved) ? TacSimLookStand.Saved : TacSimLookStand.Changed;

        /// <summary>In what the picked look differs from the saved one. Nothing while none is saved.</summary>
        internal IReadOnlyList<TacSimLookPart> Differs
        {
            get
            {
                var parts = new List<TacSimLookPart>();
                if (Saved == null) return parts;
                // What a body cannot have counts for nothing.
                TacSimAvatarProfile now = _draft.Clone(), saved = Saved.Clone();
                now.ClampForArchetype();
                saved.ClampForArchetype();
                void Of(TacSimLookPart part, bool same)
                {
                    if (!same) parts.Add(part);
                }
                Of(TacSimLookPart.Body, now.Archetype == saved.Archetype);
                Of(TacSimLookPart.Face, now.Face == saved.Face);
                Of(TacSimLookPart.Hair, now.Hair == saved.Hair);
                Of(TacSimLookPart.Bangs, now.Bangs == saved.Bangs);
                Of(TacSimLookPart.Eyes, now.Eyes == saved.Eyes);
                Of(TacSimLookPart.HairColor, now.HairColor == saved.HairColor);
                Of(TacSimLookPart.Tips, now.HairTip == saved.HairTip);
                Of(TacSimLookPart.Outfit, now.Outfit == saved.Outfit);
                Of(TacSimLookPart.Gear, now.Gear == saved.Gear);
                Of(TacSimLookPart.Suit, now.PrimaryHex == saved.PrimaryHex);
                Of(TacSimLookPart.Trim, now.AccentHex == saved.AccentHex);
                return parts;
            }
        }

        /// <summary>Something of it is another now: draw it anew.</summary>
        internal event Action OnChanged;
        /// <summary>Show this look on the player, in the world too.</summary>
        internal event Action<TacSimAvatarProfile> OnPreview;
        /// <summary>The player picked a body, before <see cref="OnPreview"/>.</summary>
        internal event Action<PlayerAvatarPreset> OnBody;
        /// <summary>This look went out as the player's own.</summary>
        internal event Action<TacSimAvatarProfile> OnWent;
        /// <summary>The removal of the saved look went out.</summary>
        internal event Action OnRemoved;
        /// <summary>The server did not take the look that the player saved, and no window is open that could show it.</summary>
        internal event Action OnMissed;

        private static bool IsSame(TacSimAvatarProfile one, TacSimAvatarProfile other) => string.Equals(one.ToWireSpec(), other.ToWireSpec(), StringComparison.Ordinal);

        // ---- What the player picks ------------------------------------------------------------------------------------------

        private void Picked()
        {
            _draft.ClampForArchetype();
            IsRefused = false;
            OnChanged?.Invoke();
            OnPreview?.Invoke(_draft.Clone());
        }

        /// <summary>The next one, or with -1 the one before. Behind the last comes the first.</summary>
        private static int Turn(int at, int step, int last) => ((at + step) % (last + 1) + last + 1) % (last + 1);

        internal void PickBody(PlayerAvatarPreset body)
        {
            _draft.SwitchArchetype(body);
            IsRefused = false;
            OnChanged?.Invoke();
            OnBody?.Invoke(body);
            OnPreview?.Invoke(_draft.Clone());
        }

        internal void TurnFace(int step)
        {
            _draft.Face = Turn(_draft.Face, step, TacSimAvatarProfile.GetMaxFaceIndex(_draft.Archetype));
            Picked();
        }

        internal void TurnHair(int step)
        {
            _draft.Hair = Turn(_draft.Hair, step, TacSimAvatarProfile.GetMaxHairIndex(_draft.Archetype));
            Picked();
        }

        internal void TurnBangs(int step)
        {
            int last = TacSimAvatarProfile.GetMaxBangsIndex(_draft.Archetype);
            if (last == 0) return;
            _draft.Bangs = Turn(_draft.Bangs, step, last);
            Picked();
        }

        internal void TurnEyes(int step)
        {
            _draft.Eyes = Turn(_draft.Eyes, step, TacSimAvatarProfile.MaxEyeIndex);
            Picked();
        }

        internal void PickOutfit(int outfit)
        {
            _draft.Outfit = outfit;
            Picked();
        }

        /// <param name="color">Its place in <see cref="TacSimAvatarProfile.HairSwatches"/>.</param>
        internal void PickHairColor(int color)
        {
            _draft.HairColor = color;
            Picked();
        }

        /// <param name="tip">0 for the color of the hair, and else one more than the place in <see cref="TacSimAvatarProfile.HairSwatches"/>.</param>
        internal void PickTips(int tip)
        {
            _draft.HairTip = tip;
            Picked();
        }

        /// <summary>Puts a piece of gear on, or takes it off. One that this body cannot wear changes nothing.</summary>
        internal void TurnGear(AvatarGearFlags piece)
        {
            if (TacSimAvatarProfile.GetGearLabel(_draft.Archetype, piece) == null) return;
            _draft.SetGear(piece, !_draft.HasGear(piece));
            Picked();
        }

        /// <summary>The player's own suit color. Only the last outfit shows it, so the look turns to that one.</summary>
        internal void PickSuit(string hex)
        {
            _draft.PrimaryHex = TacSimAvatarProfile.SanitizeHex6(hex, _draft.PrimaryHex);
            PickOutfit(TacSimAvatarProfile.MaxOutfitIndex);
        }

        /// <summary>The same for the visor and the trim.</summary>
        internal void PickTrim(string hex)
        {
            _draft.AccentHex = TacSimAvatarProfile.SanitizeHex6(hex, _draft.AccentHex);
            PickOutfit(TacSimAvatarProfile.MaxOutfitIndex);
        }

        /// <summary>Everything anew but the body.</summary>
        internal void Random()
        {
            _draft.Randomize();
            Picked();
        }

        /// <summary>Goes back to <see cref="Kept"/>, and shows that on the player again.</summary>
        internal void Undo()
        {
            if (!IsChanged) return;
            _draft = _kept.Clone();
            Picked();
        }

        /// <summary>The window in which the look is picked opened or closed. One that only lies under another is still open. What is not saved goes with it.</summary>
        internal void SetOpen(bool open)
        {
            _isOpen = open;
            if (open) return;
            IsRefused = false;
            Undo();
        }

        // ---- What went out, and what the server says --------------------------------------------------------------------------

        private void Keep(string wire)
        {
            _draft.ClampForArchetype();
            (_keptBefore, _wireBefore) = (_kept, _wire);
            (_kept, _wire) = (_draft.Clone(), wire);
            (IsSent, IsRefused, _sentAt) = (true, false, null);
        }

        /// <summary>The picked look went out. It counts as saved only once the server holds it.</summary>
        internal void Went()
        {
            Keep(_draft.ToWireSpec());
            (_isRemoval, _isPressed) = (false, true);
            _draft.SaveLocal();
            OnChanged?.Invoke();
            OnWent?.Invoke(_draft.Clone());
        }

        /// <summary>The kept look went out by itself, as at the login.</summary>
        internal void WentByItself()
        {
            (_keptBefore, _wireBefore) = (_kept, _wire);
            (IsSent, IsRefused, _isRemoval, _isPressed, _sentAt) = (true, false, false, false, null);
            OnChanged?.Invoke();
        }

        /// <summary>The removal of the saved look went out. The body goes on with its plain look.</summary>
        internal void Removed()
        {
            _draft = TacSimAvatarProfile.CreateDefault(_draft.Archetype);
            Keep(string.Empty);
            (_isRemoval, _isPressed) = (true, false);
            OnChanged?.Invoke();
            OnPreview?.Invoke(_draft.Clone());
            OnRemoved?.Invoke();
        }

        /// <summary>
        /// The server refused what went out last. The picked look stays while the window is open, and goes with it as all that is not saved. After a removal the
        /// saved one comes back.
        /// </summary>
        internal void Refused() => ComesBack(isRefused: true);

        /// <summary>Nothing came for what went out last, so nobody knows whether it is done. It can go out again. When the server did do it, it tells of that later.</summary>
        internal void NoAnswer() => ComesBack(isRefused: false);

        /// <summary>In each frame, also while the window is closed. What went out is waited for as long as every act of the kit.</summary>
        internal void Tick(float now)
        {
            if (!IsSent) _sentAt = null;
            else if (_sentAt == null) _sentAt = now;
            else if (now > _sentAt + TacSimKitDesk.SentSeconds) NoAnswer();
        }

        private void ComesBack(bool isRefused)
        {
            if (!IsSent) return;
            (_kept, _wire) = (_keptBefore, _wireBefore);
            (IsSent, IsRefused) = (false, isRefused && _isOpen);
            // No window is there to show that the picked look is not saved, so it is not worn either.
            bool goesBack = _isRemoval || !_isOpen && IsChanged, isMissed = !_isOpen && _isPressed && !isRefused;
            if (goesBack) _draft = _kept.Clone();
            OnChanged?.Invoke();
            if (goesBack) OnPreview?.Invoke(_draft.Clone());
            _isRemoval = false;
            // A refusal has a line of its own.
            if (isMissed) OnMissed?.Invoke();
        }

        /// <summary>The look with which a character comes into the game, before the server has said anything.</summary>
        /// <param name="isPickedHere">It was picked at the login, and is not the one that this computer kept from the server.</param>
        internal void Begin(TacSimAvatarProfile look, bool isPickedHere)
        {
            (Saved, IsTold) = (null, false);
            Take(look, isPickedHere ? string.Empty : look.ToWireSpec());
        }

        /// <summary>The server holds this look, or, with null, holds none any more.</summary>
        /// <returns>False when the player is in the middle of picking: the picked look stays until it is saved or the window closes.</returns>
        internal bool Adopt(TacSimAvatarProfile look)
        {
            (Saved, IsTold) = (look?.Clone(), true);
            return Take(look ?? TacSimAvatarProfile.CreateDefault(), look != null ? look.ToWireSpec() : string.Empty);
        }

        /// <summary>The server said that it holds no look. Whether the one from the login goes to it now is not decided here.</summary>
        internal void ToldNone()
        {
            (Saved, IsTold) = (null, true);
            // While a look is on its way there is none yet.
            if (_isRemoval) (IsSent, _isRemoval) = (false, false);
            OnChanged?.Invoke();
        }

        /// <summary>This is the kept look from now on.</summary>
        /// <param name="wire">What the server holds as far as this client knows.</param>
        private bool Take(TacSimAvatarProfile look, string wire)
        {
            // It tells of another look than the one that the player sent: after a lost connection, or because another device saved. Ours is not saved then, and
            // stays picked while the window is open.
            bool isMissed = IsSent && _isPressed && wire != _wire, stays = IsInHand || isMissed && _isOpen;
            _wire = wire;
            (IsSent, IsRefused, _isRemoval) = (false, false, false);
            _kept = look.Clone();
            _kept.ClampForArchetype();
            if (!stays) _draft = _kept.Clone();
            OnChanged?.Invoke();
            if (isMissed && !_isOpen) OnMissed?.Invoke();
            return !stays;
        }

        // ---- What others read --------------------------------------------------------------------------------------------------

        /// <summary>The game's line about the saved look, and null for none.</summary>
        internal string Line { get; private set; }
        internal bool IsLineTold { get; private set; }
        /// <summary>The player's own words, as the server holds them, and null for none.</summary>
        internal string Own { get; private set; }
        internal bool IsOwnTold { get; private set; }

        /// <summary>The server told one of the two.</summary>
        internal event Action OnWords;
        /// <summary>Another character plays: what was typed for the last one goes.</summary>
        internal event Action OnForgotten;

        internal void TellLine(string line)
        {
            (Line, IsLineTold) = (string.IsNullOrEmpty(line) ? null : line, true);
            OnWords?.Invoke();
        }

        internal void TellOwn(string own)
        {
            (Own, IsOwnTold) = (string.IsNullOrEmpty(own) ? null : own, true);
            OnWords?.Invoke();
        }

        /// <summary>Another character plays. Nothing that the server said of the last one stays, and the look that is shown does until the next one brings another.</summary>
        internal void Forget()
        {
            (Saved, IsTold, IsSent, IsRefused, _isRemoval) = (null, false, false, false, false);
            (Line, IsLineTold, Own, IsOwnTold) = (null, false, null, false);
            OnForgotten?.Invoke();
            OnChanged?.Invoke();
        }
    }
}
