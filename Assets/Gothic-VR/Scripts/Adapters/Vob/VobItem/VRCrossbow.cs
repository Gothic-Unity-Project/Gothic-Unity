using Gothic.Core.Adapters.Properties.Vobs;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Const;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Npc;
using Gothic.VR.Services;
using Gothic.VR.Interaction.Models;
using Gothic.VR.Interaction.Ports;
using Reflex.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.VR.Adapters.Vob.VobItem
{
    /// <summary>
    /// A held crossbow shoots bolts. Aim = the crossbow itself (a two-hand grab is oriented by both hands), the
    /// trigger of a holding hand fires. Like the engine (OpenGothic Npc::shootBow): 1 munition item (bolt) per shot
    /// from the hero's inventory, 30 m/s with gravity, damage via RangedHit.
    /// The "crossbowReload" option (Immersion menu, on by default): after a shot the string sits at the prod
    /// (VRCrossbowString, Gothic's own shapes) - the free hand takes it there (trigger), pulls it back along the stock
    /// and it locks at the end (BowReload, like the NPCs' t_CBowReload). Let go earlier, it snaps back. A cocked
    /// crossbow shows a bolt on the stock if the hero has one - that bolt flies.
    /// Off (or a mesh without the shapes): it reloads by itself after VRConstants.Ranged.CrossbowReloadSeconds.
    /// A burst crossbow (ProjectileService.GetBurstShots, e.g. The Chronicles of Myrtana's southerner's crossbow) fires
    /// all its bolts on one trigger press, VRConstants.Ranged.CrossbowBurstIntervalSeconds apart, then reloads once.
    /// If its shapes move a lever (VRCrossbowString.HasLever), the free hand may cock it with the lever instead: take
    /// the lever's tip (trigger) and pull it down.
    /// The component stays on the crossbow; VRVobItem switches it with SetHeld (disabled = not held). The first grab's
    /// setup runs in the next Update, not inside the backend's grab event.
    /// </summary>
    public class VRCrossbow : MonoBehaviour, IVrHoldable
    {
        [Inject] private readonly VRPlayerService _vrPlayerService;
        [Inject] private readonly IVrInput _vrInput;
        [Inject] private readonly NpcService _npcService;
        [Inject] private readonly AudioService _audioService;
        [Inject] private readonly VRWeaponService _vrWeaponService;
        [Inject] private readonly VRRangedService _vrRangedService;
        [Inject] private readonly VrHapticsService _hapticsService;
        [Inject] private readonly ConfigService _configService;
        [Inject] private readonly FightService _fightService;

        private static readonly VrHandSide[] _hands = { VrHandSide.Left, VrHandSide.Right };

        // Meters from the string (nock) in which the free hand's trigger takes it, the share of the way that locks it.
        // The trigger, not the grip: the grip near the stock grabbed the crossbow itself.
        private const float _grabStringDistance = 0.12f;
        private const float _lockProgress = 0.97f;
        private const float _hapticStep = 0.1f;
        private const float _ammoCheckSeconds = 0.5f;

        private ItemInstance _item;
        private ItemInstance _munition;
        private Vector3 _localForward = Vector3.forward;
        private Vector3 _localMuzzle;
        private bool _isLoaded = true;
        private float _reloadTimer;
        private bool _hasLoggedNoAmmo;
        // Bolts of the current burst still to fire, the time to the next one and the hand that pulled the trigger.
        private int _burstShotsLeft;
        private float _burstTimer;
        private VrHandSide _burstHand;

        private VRCrossbowString _string;
        private bool _isManualReload;
        private bool _isPulling;
        private VrHandSide _pullHand;
        // The pull moves the lever (a burst crossbow with one), not the string.
        private bool _isPullingLever;
        private float _lastHapticProgress;
        private GameObject _bolt;
        private bool _hasAmmo;
        private float _nextAmmoCheck;

        private bool _isHeld;
        // The first grab: the setup (VRCrossbowString) waits for the next Update, outside the grab event.
        private bool _isHoldPending;
        private bool _isSetUp;
        private bool _isSetupFailed;

        private void Awake()
        {
            this.Inject();
            // Runs only while held (SetHeld).
            enabled = false;
        }

        /// <summary>
        /// A hand took the crossbow (true) or the last hand let it go (false). A second hand changes nothing.
        /// </summary>
        public void SetHeld(bool isHeld)
        {
            if (isHeld == (_isHeld || _isHoldPending))
                return;

            // Set up already (or failed): switching is cheap, a hand -> hand swap in one frame stays seamless.
            if (isHeld && (_isSetUp || _isSetupFailed))
            {
                Hold();
                return;
            }

            if (isHeld)
            {
                _isHoldPending = true;
                enabled = true;
                return;
            }

            // Let go before the pending setup ran: nothing was shown yet.
            if (_isHoldPending)
            {
                _isHoldPending = false;
                enabled = false;
                return;
            }

            LetGo();
        }

        private void Hold()
        {
            if (!TrySetup())
            {
                enabled = false;
                return;
            }

            _isHeld = true;
            _isPulling = false;
            _nextAmmoCheck = 0f;
            _isLoaded = true;
            _reloadTimer = 0f;
            _isManualReload = false;
            // The cocked state lives on the item (VRCrossbowString) - a fired crossbow picked up again stays fired.
            if (_string.IsAnimated)
            {
                _isLoaded = _string.IsLoaded;
                _isManualReload = _configService.Gothic.GetInt(VRConstants.IniNames.CrossbowReload,
                    VRConstants.CrossbowReloadDefaultValue) == 1;
            }
            // Automatic reload: a crossbow picked up fired takes the whole reload time, like right after a shot.
            if (!_isLoaded)
                _reloadTimer = VRConstants.Ranged.CrossbowReloadSeconds;

            enabled = true;
            _vrWeaponService.UpdateHeroWeaponState();
            Logger.Log($"[VRCrossbow] {_item.Name} readied - munition={_munition?.Name ?? "none"} " +
                       $"forward(local)={_localForward} muzzle(local)={_localMuzzle} loaded={_isLoaded} " +
                       $"manualReload={_isManualReload}", LogCat.VR);
        }

        private void LetGo()
        {
            _isHeld = false;
            enabled = false;

            // Let go mid-pull: the string snaps back.
            if (_isPulling)
                _string.SetProgress(0f);
            _isPulling = false;
            _burstShotsLeft = 0;
            DestroyBolt();
            _vrWeaponService.UpdateHeroWeaponState();
        }

        /// <summary>
        /// Once per crossbow, in the Update after the first grab: munition, aim axes and the string (VRCrossbowString).
        /// </summary>
        private bool TrySetup()
        {
            if (_isSetUp || _isSetupFailed)
                return _isSetUp;

            _item = GetComponentInParent<VobLoader>()?.Container?.PropsAs<VobItemProperties2>()?.Instance;
            if (_item == null)
            {
                _isSetupFailed = true;
                Logger.LogWarning("[VRCrossbow] ItemInstance not found on parent VobLoader", LogCat.VR);
                return false;
            }

            _munition = _vrRangedService.GetMunition(_item);
            CalculateAxes();
            if (!TryGetComponent(out _string))
                _string = gameObject.AddComponent<VRCrossbowString>();
            _string.Init(_item.Visual);
            _isSetUp = true;
            return true;
        }

        private void OnDestroy()
        {
            DestroyBolt();
        }

        private void Update()
        {
            if (_isHoldPending)
            {
                _isHoldPending = false;
                Hold();
                return;
            }

            if (!_isHeld)
                return;

            if (_burstShotsLeft > 0)
            {
                UpdateBurst();
                return;
            }

            if (!_isLoaded)
            {
                if (_isManualReload)
                {
                    UpdateManualReload();
                }
                else
                {
                    _reloadTimer -= Time.deltaTime;
                    if (_reloadTimer <= 0f)
                    {
                        _isLoaded = true;
                        if (_string != null)
                            _string.SetProgress(1f);
                        PlaySfx(Constants.SfxCrossbowReload);
                    }
                }
            }

            UpdateBolt();

            if (!IsTriggerPressed(out var handSide))
                return;

            // No shooting while knocked out.
            if (_npcService.GetHeroContainer()?.Props.BodyState == VmGothicEnums.BodyState.BsUnconscious)
                return;

            if (!_isLoaded)
                return;

            Shoot(handSide);
        }

        private bool IsTriggerPressed(out VrHandSide handSide)
        {
            handSide = VrHandSide.Right;
            if (_vrInput.IsSimulator)
                return Keyboard.current[Key.R].wasPressedThisFrame;

            foreach (var side in _hands)
            {
                var heldItem = side == VrHandSide.Left ? _vrPlayerService.GrabbedItemLeft : _vrPlayerService.GrabbedItemRight;
                if (heldItem != gameObject)
                    continue;

                if (_vrInput.GetButton(side, VrButton.Trigger).IsJustActivated)
                {
                    handSide = side;
                    var isOneHanded = _vrRangedService.IsOneHandedCrossbow(_npcService.GetHeroContainer());
                    if (!isOneHanded && !_vrPlayerService.IsDualGrabbed)
                    {
                        // Too heavy for one hand - hold it with both (a crossbow master shoots one-handed).
                        _hapticsService.Vibrate(side, VrHapticPreset.Warning);
                        return false;
                    }
                    return true;
                }
            }

            return false;
        }

        private void Shoot(VrHandSide handSide)
        {
            var hero = _npcService.GetHeroContainer();
            if (hero == null || _munition == null)
                return;

            // Without the crossbow's requirements it doesn't shoot.
            if (!_fightService.CheckHeroWeaponRequirement(_item, isMessageShown: true))
            {
                _hapticsService.Vibrate(handSide, VrHapticPreset.Error);
                return;
            }

            if (!_vrRangedService.HasAmmo(hero, _munition))
            {
                if (!_hasLoggedNoAmmo)
                    Logger.Log($"[VRCrossbow] No {_munition.Name} left in the inventory.", LogCat.VR);
                _hasLoggedNoAmmo = true;
                _hapticsService.Vibrate(handSide, VrHapticPreset.Error);
                return;
            }
            _hasLoggedNoAmmo = false;

            FireBolt(hero, handSide);

            _isLoaded = false;
            _reloadTimer = VRConstants.Ranged.CrossbowReloadSeconds;
            if (_string != null)
                _string.SetProgress(0f);

            var burstShots = _vrRangedService.GetBurstShots(_item);
            if (burstShots <= 1)
                return;
            _burstShotsLeft = burstShots - 1;
            _burstTimer = VRConstants.Ranged.CrossbowBurstIntervalSeconds;
            _burstHand = handSide;
            Logger.Log($"[VRCrossbow] {_item.Name}: burst of {burstShots} bolts", LogCat.VR);
        }

        /// <summary>
        /// One bolt: from the inventory, flying from the stock (the shown bolt) or the muzzle.
        /// </summary>
        private void FireBolt(NpcContainer hero, VrHandSide handSide)
        {
            _vrRangedService.ConsumeAmmo(hero, _munition);

            var forward = transform.TransformDirection(_localForward).normalized;
            // The bolt on the stock flies from where it lies.
            var origin = _bolt != null ? _bolt.transform.position : transform.TransformPoint(_localMuzzle);
            var bolt = _bolt;
            _bolt = null;
            _vrRangedService.Shoot(hero, _item, _munition, origin, forward, ProjectileService.ProjectileSpeed, 1f, bolt);

            PlaySfx(Constants.SfxCrossbowShoot);
            _hapticsService.Vibrate(handSide, VrHapticPreset.Success);
        }

        /// <summary>
        /// The rest of a burst: one bolt per interval while there are bolts in the inventory. No reload in between.
        /// </summary>
        private void UpdateBurst()
        {
            _burstTimer -= Time.deltaTime;
            if (_burstTimer > 0f)
                return;

            var hero = _npcService.GetHeroContainer();
            if (hero == null || hero.Props.BodyState == VmGothicEnums.BodyState.BsUnconscious ||
                !_vrRangedService.HasAmmo(hero, _munition))
            {
                _burstShotsLeft = 0;
                return;
            }

            FireBolt(hero, _burstHand);
            _burstShotsLeft--;
            _burstTimer = VRConstants.Ranged.CrossbowBurstIntervalSeconds;
        }

        /// <summary>
        /// The free hand grabs the string at the prod and pulls it back along the stock; at the end it locks.
        /// A burst crossbow with a lever: the hand may take the lever's tip instead and pull it down.
        /// </summary>
        private void UpdateManualReload()
        {
            if (!_isPulling)
            {
                if (!TryGetFreeHand(out var side) ||
                    !_vrInput.GetButton(side, VrButton.Trigger).IsJustActivated)
                    return;
                var hand = _vrPlayerService.GetHandModelGo(side);
                if (hand == null)
                    return;
                var handPosition = hand.transform.position;
                var isAtString = Vector3.Distance(handPosition, transform.TransformPoint(_string.CurrentNockLocal)) <=
                                 _grabStringDistance;
                var isAtLever = !isAtString && _string.HasLever && _vrRangedService.GetBurstShots(_item) > 1 &&
                                Vector3.Distance(handPosition, transform.TransformPoint(_string.CurrentLeverLocal)) <=
                                _grabStringDistance;
                if (!isAtString && !isAtLever)
                    return;
                if (_npcService.GetHeroContainer()?.Props.BodyState == VmGothicEnums.BodyState.BsUnconscious)
                    return;

                _isPulling = true;
                _isPullingLever = isAtLever;
                _pullHand = side;
                _lastHapticProgress = _string.Progress;
                _hapticsService.Vibrate(side, VrHapticPreset.Info);
                Logger.Log($"[VRCrossbow] {_item.Name}: {(isAtLever ? "lever" : "string")} grabbed ({side})",
                    LogCat.VR);
                return;
            }

            var pullingHand = _vrPlayerService.GetHandModelGo(_pullHand);
            if (pullingHand == null || !_vrInput.GetButton(_pullHand, VrButton.Trigger).IsActive)
            {
                // Let go before it locked: the string snaps back to the prod.
                _isPulling = false;
                _string.SetProgress(0f);
                Logger.Log($"[VRCrossbow] {_item.Name}: string let go - not cocked", LogCat.VR);
                return;
            }

            var fired = transform.TransformPoint(_isPullingLever ? _string.FiredLeverLocal : _string.FiredNockLocal);
            var cocked = transform.TransformPoint(_isPullingLever ? _string.CockedLeverLocal : _string.CockedNockLocal);
            var way = cocked - fired;
            var progress = Mathf.Clamp01(Vector3.Dot(pullingHand.transform.position - fired, way) / way.sqrMagnitude);
            _string.SetProgress(progress >= _lockProgress ? 1f : progress);

            if (Mathf.Abs(progress - _lastHapticProgress) >= _hapticStep)
            {
                _lastHapticProgress = progress;
                _hapticsService.Vibrate(_pullHand, VrHapticPreset.Info);
            }

            if (progress < _lockProgress)
                return;

            _isPulling = false;
            _isLoaded = true;
            PlaySfx(Constants.SfxBowReload);
            _hapticsService.Vibrate(_pullHand, VrHapticPreset.Success);
            Logger.Log($"[VRCrossbow] {_item.Name}: cocked", LogCat.VR);
        }

        /// <summary>
        /// The hand not holding the crossbow - empty (both hands on the crossbow: let go with one to reload).
        /// </summary>
        private bool TryGetFreeHand(out VrHandSide side)
        {
            side = VrHandSide.Right;
            var isLeft = _vrPlayerService.GrabbedItemLeft == gameObject;
            var isRight = _vrPlayerService.GrabbedItemRight == gameObject;
            if (isLeft == isRight)
                return false;

            side = isLeft ? VrHandSide.Right : VrHandSide.Left;
            var otherItem = isLeft ? _vrPlayerService.GrabbedItemRight : _vrPlayerService.GrabbedItemLeft;
            return otherItem == null;
        }

        /// <summary>
        /// A cocked crossbow (with the shapes) shows a bolt on the stock if the hero has one: its tail at the string.
        /// </summary>
        private void UpdateBolt()
        {
            if (_string == null || !_string.IsAnimated || _munition == null)
                return;

            if (Time.time >= _nextAmmoCheck)
            {
                _nextAmmoCheck = Time.time + _ammoCheckSeconds;
                var hero = _npcService.GetHeroContainer();
                _hasAmmo = hero != null && _vrRangedService.HasAmmo(hero, _munition);
            }

            var isShown = _isLoaded && _hasAmmo;
            if (!isShown)
            {
                DestroyBolt();
                return;
            }
            if (_bolt != null)
                return;

            _bolt = _vrRangedService.CreateAmmoVisual(_munition, transform);
            var mesh = _bolt.transform.GetChild(0);
            var bounds = ProjectileService.GetLocalBounds(_bolt);
            mesh.localPosition -= new Vector3(0f, 0f, bounds.min.z);
            _bolt.transform.localScale = Vector3.one / Mathf.Max(transform.lossyScale.x, 0.0001f);
            _bolt.transform.SetLocalPositionAndRotation(_string.CockedNockLocal,
                Quaternion.LookRotation(_localForward, Vector3.up));
        }

        private void DestroyBolt()
        {
            if (_bolt != null)
                Destroy(_bolt);
            _bolt = null;
        }

        /// <summary>
        /// Forward = the barrel axis, pointing to the wider end (prod/arms). Muzzle = that end. Once per crossbow
        /// (TrySetup).
        /// </summary>
        private void CalculateAxes()
        {
            _localForward = ProjectileService.GetLongAxis(gameObject, towardsWiderEnd: true, isAsymmetryAxis: true);

            var bounds = ProjectileService.GetLocalBounds(gameObject);
            var halfLength = Vector3.Scale(bounds.extents, _localForward).magnitude;
            _localMuzzle = bounds.center + _localForward * halfLength;
        }

        private void PlaySfx(string sfxName)
        {
            var clip = _audioService.GetRandomSoundClip(sfxName);
            if (clip != null)
                _audioService.PlaySfxAtPoint(clip, transform.position);
        }
    }
}
