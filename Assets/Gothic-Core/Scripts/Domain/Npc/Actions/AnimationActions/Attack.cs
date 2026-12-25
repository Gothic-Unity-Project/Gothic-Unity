using Gothic.Core.Models.Npc;
using System;
using Gothic.Core.Const;
using UnityEngine;
using Logger = Gothic.Core.Logging.Logger;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Random = UnityEngine.Random;
using Vector3 = UnityEngine.Vector3;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    public class Attack : AbstractAnimationAction
    {
        [Inject] private readonly NpcAiService _npcAiService;
        [Inject] private readonly ProjectileService _projectileService;
        [Inject] private readonly NpcHelperService _npcHelperService;
        [Inject] private readonly FightService _fightService;

        private NpcInstance _enemy => Props.EnemyNpc ?? Props.StateOther;

        private FightAiMove _move;
        
        // e.g., when a Zombie is spawned away, it won't fight, but instead start to walk again. We need to say to the
        // game: you're about 30cm closer than the center of NPC/Monster/Hero.
        // TODO - We might need a more mature alternative in the future if other monsters need different distances.
        private const float _npcMonsterVolumina = 0.3f;

        
        public Attack(AnimationAction action, NpcContainer npcData) : base(action, npcData)
        {
        }

        public override void Start()
        {
            if (_enemy == null)
            {
                Logger.LogWarning($"AI_Attack(): no enemy target for NPC guild={Vob.GuildTrue}, skipping.", LogCat.Ai);
                IsFinishedFlag = true;
                return;
            }

            // Like the engine (OpenGothic Npc::implAttack, "vanilla behavior,
            // required for orcs in G1 orcgraveyard"), AI_Attack without a drawn weapon draws the melee weapon first -
            // a berzerk victim fought with fists. The next AI_Attack of the loop fights with it.
            if ((VmGothicEnums.WeaponState)Vob.FightMode == VmGothicEnums.WeaponState.NoWeapon)
            {
                _npcAiService.ExtAiDrawWeapon(NpcInstance);
                IsFinishedFlag = true;
                return;
            }

            if (TryGiveUpOutOfRangedReach())
                return;

            if (TryHandleOutOfMeleeHeight())
                return;

            // The instance's tactic: scripts change it there (The Chronicles Of Myrtana's bosses switch tactics when
            // hit, ONDAMAGE_RANDOMFAI), the VOB has the one of the start until the next save.
            var tactic = UpdateSpellMonsterMelee(out var meleeTactic) ? meleeTactic : NpcInstance.FightTactic;
            // Like the engine (OpenGothic FightAlgo::fillQueue), the first table that has a move: after a hit it took
            // FA_MY_W_STRAFE, the hero starting a hit FA_ENEMY_(STORM)PREHIT (parry, jump back, strafe), else the one
            // of range and focus.
            var hitMove = TakeAfterHitMove(tactic);
            var prehitTemplate = hitMove == FightAiMove.Nop ? FindPrehitTemplate() : null;
            var prehitAi = prehitTemplate != null ? VmCacheService.TryGetFightAiData(prehitTemplate, tactic) : null;
            var prehitMove = prehitAi?.GetRandomMove() ?? FightAiMove.Nop;
            if (hitMove != FightAiMove.Nop)
                _move = hitMove;
            else if (prehitMove != FightAiMove.Nop)
            {
                _move = prehitMove;
                Logger.Log($"[Prehit] {NpcInstance.GetName(NpcNameSlot.Slot0)} reacts to the hero's swing: " +
                           $"{string.Format(prehitTemplate, tactic)} -> {_move}", LogCat.Fight);
            }
            else
            {
                // Null when the FIGHT VM couldn't be loaded at all (e.g. a mod DAT ZenKit can't parse and
                // no loose fallback existed — see ResourceCacheService.TryGetDaedalusVm). Plain Attack
                // keeps combat functional without move tables, instead of NRE-ing the whole AiHandler.
                var fightAi = VmCacheService.TryGetFightAiData(FindAiFunctionTemplate(), tactic);
                _move = fightAi?.GetRandomMove() ?? FightAiMove.Attack;
            }
            _move = AvoidBlockedShot(_move);
            Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)} move={_move} " +
                       $"fightMode={(VmGothicEnums.WeaponState)Vob.FightMode} tactic={tactic}" +
                       (NpcContainer.IsSpellMonsterInMelee ? " (spell monster in melee)" : ""), LogCat.Ai);
            StartAttackAction();
        }

        /// <summary>
        /// An archer/crossbowman/mage whose target, the hero, got out of the reach
        /// of its shots (the engine's MaxBowRange 45 m / MaxMagRange 35 m, FightConst) gives up - the attack state ends
        /// like the script's own "...Gegner außerhalb Fernkampfreichweite" (HAI_DIST_ABORT_RANGED, 35 m), so it
        /// doesn't stand there shooting into nothing. ZS_Attack_End puts the weapon away (B_RemoveWeapon) and the NPC
        /// goes back to its routine; the give-up cooldown keeps it from coming back at once.
        /// </summary>
        private bool TryGiveUpOutOfRangedReach()
        {
            if (Props.CurrentLoopState != LoopState.Loop)
                return false;

            var weaponState = (VmGothicEnums.WeaponState)Vob.FightMode;
            if (weaponState is not (VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow or
                VmGothicEnums.WeaponState.Mage))
                return false;

            var hero = GameStateService.GothicVm.GlobalHero as NpcInstance;
            if (hero == null || _enemy.Index != hero.Index)
                return false;

            var reach = weaponState == VmGothicEnums.WeaponState.Mage
                ? FightConst.MaxMagRangeMeters
                : FightConst.MaxBowRangeMeters;
            var distance = GetDistance();
            if (distance <= reach)
                return false;

            Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)}: hero out of {weaponState} reach " +
                       $"({distance:F1} m > {reach:F1} m) - giving up, weapon away, back to the routine", LogCat.Ai);
            Props.AnimationQueue.Clear();
            Props.CurrentLoopState = LoopState.End;
            IsFinishedFlag = true;
            return true;
        }

        // A melee fighter reaches up/down to at least this (m) or its body's height.
        private const float _minMeleeReachHeight = 1.2f;
        // An enemy below the feet is reached this far (m) at least - a slope isn't a wall.
        private const float _minMeleeReachDepth = 2.5f;
        // The height only counts within this many attack ranges (horizontal) - farther away it chases.
        private const float _meleeHeightCheckRangeFactor = 1.5f;
        // Unreachable in melee this long (s) - it gives up.
        private const float _meleeUnreachableGiveUpSeconds = 8f;

        /// <summary>
        /// A melee fighter can't hit an enemy whose feet are above its body (the
        /// hero on a rock above wolves) or who stands far below it (orcs at the foot of a castle wall). The distance
        /// was 3D, so wolves bit a hero up a rock and guards ran off the wall into the orcs.
        /// - Unreachable: no attack, it turns towards the enemy and waits.
        /// - With a ranged weapon equipped (a guard on the wall): it takes it (the next AI_Attack shoots).
        /// - Unreachable for _meleeUnreachableGiveUpSeconds: it gives up like an archer out of reach (attack state
        ///   ends, ZS_Attack_End puts the weapon away, the chase cooldown keeps it from coming back at once).
        /// </summary>
        private bool TryHandleOutOfMeleeHeight()
        {
            var weaponState = (VmGothicEnums.WeaponState)Vob.FightMode;
            var enemy = _enemy.GetUserData();
            if (enemy?.Go == null || NpcContainer.IsSpellMonsterInMelee ||
                weaponState is VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow or
                    VmGothicEnums.WeaponState.Mage)
            {
                Props.MeleeUnreachableSince = -1f;
                return false;
            }

            // Only right at the enemy: farther away it chases him as usual - 1-2 m of slope stopped the chase at once.
            var offset = enemy.Go.transform.position - NpcGo.transform.position;
            var horizontalDistance = new Vector2(offset.x, offset.z).magnitude - _npcMonsterVolumina;
            if (horizontalDistance > GetAttackRange() * _meleeHeightCheckRangeFactor)
            {
                Props.MeleeUnreachableSince = -1f;
                return false;
            }

            var heightDifference = offset.y;
            var isAbove = heightDifference > GetBodyHeight(NpcContainer);
            var isBelow = -heightDifference > Mathf.Max(_minMeleeReachDepth, GetBodyHeight(enemy));
            if (!isAbove && !isBelow)
            {
                Props.MeleeUnreachableSince = -1f;
                return false;
            }

            var name = NpcInstance.GetName(NpcNameSlot.Slot0);
            if (Props.MeleeUnreachableSince < 0f)
            {
                Props.MeleeUnreachableSince = Time.time;
                Logger.Log($"[Attack] {name}: enemy {(isAbove ? "above" : "below")} melee reach " +
                           $"({heightDifference:F1} m) - no attack", LogCat.Ai);

                if (_npcHelperService.HasFightEquippedRangedWeapon(NpcInstance))
                {
                    Logger.Log($"[Attack] {name} takes the ranged weapon", LogCat.Ai);
                    _npcAiService.ExtAiReadyRangedWeapon(NpcInstance);
                    IsFinishedFlag = true;
                    return true;
                }
            }

            if (Time.time - Props.MeleeUnreachableSince > _meleeUnreachableGiveUpSeconds &&
                Props.CurrentLoopState == LoopState.Loop)
            {
                Logger.Log($"[Attack] {name}: enemy out of melee reach for {_meleeUnreachableGiveUpSeconds:F0} s - " +
                           "giving up, weapon away, back to the routine", LogCat.Ai);
                Props.MeleeUnreachableSince = -1f;
                Props.AnimationQueue.Clear();
                Props.CurrentLoopState = LoopState.End;
                IsFinishedFlag = true;
                return true;
            }

            _npcAiService.ExtAiTurnToNpc(NpcInstance, _enemy);
            _npcAiService.ExtAiWait(NpcInstance, 0.5f);
            IsFinishedFlag = true;
            return true;
        }

        /// <summary>
        /// Height (m) of the NPC's visible body above its feet, at least _minMeleeReachHeight.
        /// </summary>
        private static float GetBodyHeight(NpcContainer npc)
        {
            var feet = npc.Go.transform.position.y;
            var top = feet;
            foreach (var skinnedRenderer in npc.Go.GetComponentsInChildren<SkinnedMeshRenderer>())
                top = Mathf.Max(top, skinnedRenderer.bounds.max.y);
            return Mathf.Max(_minMeleeReachHeight, top - feet);
        }

        /// <summary>
        /// Mroczne Tajemnice's crawlers freeze with their web, then bite
        /// (B_SelectWeapon picks the mage or the melee crawler once). The mage crawler kept casting at a frozen hero -
        /// a freeze lock. With its target frozen or right in front of it, it fights with its melee table
        /// (FAI_MINECRAWLER) and bites; farther away it casts again. Mods with such monsters: the finite list below.
        /// </summary>
        private bool UpdateSpellMonsterMelee(out int meleeTactic)
        {
            meleeTactic = -1;
            var wasInMelee = NpcContainer.IsSpellMonsterInMelee;
            NpcContainer.IsSpellMonsterInMelee = false;
            if ((VmGothicEnums.WeaponState)Vob.FightMode != VmGothicEnums.WeaponState.Mage)
                return false;

            var vm = GameStateService.GothicVm;
            var crawlerGuild = vm.GetSymbolByName(DaedalusConst.GuildMinecrawler);
            var crawlerTactic = vm.GetSymbolByName(DaedalusConst.FaiMinecrawler);
            if (crawlerGuild == null || crawlerTactic == null || NpcInstance.Guild != crawlerGuild.GetInt(0))
                return false;

            var target = _enemy.GetUserData();
            var isFrozen = target.IsMagicFrozen();
            var meleeRange = GetAttackRange(isMelee: true);
            if (!isFrozen && GetDistance() > meleeRange * _spellMonsterMeleeRangeFactor)
            {
                if (wasInMelee)
                    Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)} back to casting", LogCat.Ai);
                return false;
            }

            meleeTactic = crawlerTactic.GetInt(0);
            NpcContainer.IsSpellMonsterInMelee = true;
            if (!wasInMelee)
                Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)} closes in to bite " +
                           $"({(isFrozen ? "target frozen" : "target close")})", LogCat.Ai);
            return true;
        }

        private const float _spellMonsterMeleeRangeFactor = 2f;

        /// <summary>
        /// Like the engine (OpenGothic Npc::takeDamage -> FightAlgo::onTakeHit, fillQueue): the first fight move after
        /// a hit the NPC took comes from FA_MY_W_STRAFE - The Chronicles Of Myrtana's strong tactics parry there,
        /// Gothic 2's few tactics with one strafe. Without a move there the usual tables decide.
        /// </summary>
        private FightAiMove TakeAfterHitMove(int tactic)
        {
            if (!Props.HasTakenFightHit)
                return FightAiMove.Nop;

            Props.HasTakenFightHit = false;
            var move = VmCacheService.TryGetFightAiData(FightConst.AttackActions.MyWStrafe, tactic)?.GetRandomMove() ??
                       FightAiMove.Nop;
            if (move != FightAiMove.Nop)
                Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)} answers the hit it took: " +
                           $"{string.Format(FightConst.AttackActions.MyWStrafe, tactic)} -> {move}", LogCat.Fight);
            return move;
        }

        /// <summary>
        /// OpenGothic FightAlgo::fillQueue: the enemy is in his "prehit" (an attack started, before its hit frame), in
        /// his weapon range, both face each other -> FA_ENEMY_STORMPREHIT while he runs, else FA_ENEMY_PREHIT.
        /// Only the hero has a prehit here - his swing in VR (GlobalEventDispatcher.HeroMeleeSwing).
        /// </summary>
        private string FindPrehitTemplate()
        {
            var enemy = _enemy?.GetUserData();
            if (enemy?.Go == null || enemy.PrefabProps == null || !enemy.PrefabProps.IsHero() ||
                Time.time > enemy.Props.MeleePrehitUntil)
                return null;

            if (GetDistance() > FightConst.HeroPrehitRangeMeters)
                return null;

            var heroFacing = enemy.PrefabProps.Head != null ? enemy.PrefabProps.Head : enemy.Go.transform;
            if (!IsInAngle(NpcGo.transform, enemy.Go.transform.position, FightConst.FocusAngle) ||
                !IsInAngle(heroFacing, NpcGo.transform.position, FightConst.HeroFocusAngle))
                return null;

            return enemy.Props.BodyState == VmGothicEnums.BodyState.BsRun
                ? FightConst.AttackActions.EnemyStormPrehit
                : FightConst.AttackActions.EnemyPrehit;
        }

        /// <summary>
        /// Horizontal angle between where the transform looks and the target.
        /// </summary>
        public static bool IsInAngle(Transform from, Vector3 target, float maxAngle)
        {
            var forward = Vector3.ProjectOnPlane(from.forward, Vector3.up);
            var direction = Vector3.ProjectOnPlane(target - from.position, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f || direction.sqrMagnitude < 0.0001f)
                return true;
            return Vector3.Angle(forward, direction) <= maxAngle;
        }

        private string FindAiFunctionTemplate()
        {
            // 60° is also assumed by Open Gothic.
            var isInFocus = _npcAiService.ExtNpcCanSeeNpc(NpcInstance, _enemy, false, 30f);
            // W-Range == Weapon range: the same distance the run stops at (AttackPlayAni), else it ran and stood.
            var distance = _fightService.GetFightDistance(NpcContainer, _enemy.GetUserData());
            var attackRange = GetAttackRange(NpcContainer.IsSpellMonsterInMelee);
            var isInWRange = distance <= attackRange;
            var isInGRange = !isInWRange && distance <= attackRange * 3; // G-Range == Goto range
            // FIXME - We need to handle an "isRunning" state for >MyGRunTo<

            // Bow, CBow, Mage: their weapon range is the bow reference range / MaxMagRange - fight logic is identical.

            var weaponState = (VmGothicEnums.WeaponState)Vob.FightMode;
            var isRangedWeapon = !NpcContainer.IsSpellMonsterInMelee &&
                                 weaponState is VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow
                                     or VmGothicEnums.WeaponState.Mage;

            // An archer facing the hero behind a pillar counts him as in
            // focus - the head-to-head line is blocked, so he only turned (already facing him) and froze. In focus, the
            // attack move reaches AvoidBlockedShot, which steps aside to a free line of shot. (Before the W-Range
            // check: bows/crossbows have a ~21 m (G1) / ~16 m (G2) W-Range, so a close archer uses the W tables.)
            if (weaponState is VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow && !isInFocus &&
                !NpcContainer.IsSpellMonsterInMelee && _enemy?.GetUserData()?.Go != null &&
                IsInAngle(NpcGo.transform, _enemy.GetUserData().Go.transform.position, _rangedFocusAngle))
                isInFocus = true;

            // Like the engine (OpenGothic FightAlgo::isInFocusAngle), a melee fighter's focus on the way to the enemy
            // is only the angle: ZS_Attack sets senses_range to 10 m, but enemies are noticed from 15 m - he drew his
            // weapon and kept turning on the spot (no focus) until the monster came closer.
            if (!isInWRange && !isRangedWeapon && _enemy?.GetUserData()?.Go != null)
                isInFocus = IsInAngle(NpcGo.transform, _enemy.GetUserData().Go.transform.position,
                    FightConst.FocusAngle);

            // NoWeapon behaves like Fist: an NPC attacked before its AI_DrawWeapon finished still needs a fight move.
            if (isInWRange)
                return isInFocus ? FightConst.AttackActions.MyWFocus : FightConst.AttackActions.MyWNoFocus;

            // Per vanilla FAI_Human_Mage.d: G-range and plain FK-range tables are Turn-only "close the
            // gap to melee" buffers — they contain no Attack moves. A unit that is itself in a ranged
            // fight mode (Bow/CBow/Mage) instead casts/shoots from FK_FOCUS_FAR, which is the only
            // table with real Attack entries for ranged combat. Without this, a mage/archer beyond
            // W-Range gets stuck cycling Turn/Strafe forever and can never actually fire.
            if (isRangedWeapon)
                return isInFocus ? FightConst.AttackActions.MyFkFocusFar : FightConst.AttackActions.MyFkNoFocusFar;

            if (isInGRange)
                return isInFocus ? FightConst.AttackActions.MyGFocus : FightConst.AttackActions.MyGFkNoFocus;

            // FK-Range == Fernkampf range. In G1 nothing is assumed to be farther away than 30m.
            return isInFocus ? FightConst.AttackActions.MyFkFocus : FightConst.AttackActions.MyGFkNoFocus;
        }

        // FIXME - In the future, we need to handle more information than just playing the attack animations. But fine
        // for the first iteration.
        // Shots in a row without a free line before the archer runs closer instead of stepping aside.
        private const int _maxBlockedShotStrafes = 2;
        // Fight turns stop inside the focus angle (30) with this tolerance.
        private const float _fightTurnToleranceDegrees = 20f;
        // Same angle as the focus check in FindAiFunctionTemplate (ExtNpcCanSeeNpc's fov).
        private const float _rangedFocusAngle = 30f;
        // -1 left, 1 right, 0 random - the side a blocked archer steps to.
        private int _strafeSide;

        /// <summary>
        /// An archer without a free line to the target (the hero behind a
        /// lantern post) steps aside to get one, after a few tries runs closer - instead of shooting into the post.
        /// </summary>
        private FightAiMove AvoidBlockedShot(FightAiMove move)
        {
            var weaponState = (VmGothicEnums.WeaponState)Vob.FightMode;
            if (weaponState is not (VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow) ||
                move is not (FightAiMove.Attack or FightAiMove.AttackSide or FightAiMove.AttackFront or
                    FightAiMove.AttackTriple or FightAiMove.AttackWhirl or FightAiMove.AttackMaster))
                return move;

            var enemy = _enemy?.GetUserData();
            if (_projectileService.HasLineOfShot(NpcContainer, enemy))
            {
                Props.BlockedShotCount = 0;
                return move;
            }

            Props.BlockedShotCount++;
            _strafeSide = _projectileService.FindClearStrafeSide(NpcContainer, enemy);
            var newMove = _strafeSide != 0 && Props.BlockedShotCount <= _maxBlockedShotStrafes
                ? FightAiMove.Strafe
                : FightAiMove.Run;
            Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)} has no free line of shot " +
                       $"({Props.BlockedShotCount}x) - {newMove}" +
                       (newMove == FightAiMove.Strafe ? (_strafeSide < 0 ? " left" : " right") : "") + " instead",
                LogCat.Fight);
            return newMove;
        }

        private void StartAttackAction()
        {
            // The combo isn't continued - its animation stops (the engine ends an
            // attack at its hit end).
            if (Props.ComboContinueAnimation != null && _move != FightAiMove.Attack)
            {
                PrefabProps.AnimationSystem.StopAnimation(Props.ComboContinueAnimation);
                Props.ComboContinueAnimation = null;
            }

            switch (_move)
            {
                case FightAiMove.Wait:
                    // We reuse this flag and close the attack action after 200ms.
                    _npcAiService.ExtAiWait(NpcInstance, 0.2f);
                    break;
                case FightAiMove.Attack:
                    _npcAiService.PlayAttackAni(NpcInstance, GetAnimName(VmGothicEnums.AnimationType.Attack), _move,
                        _enemy);
                    break;
                case FightAiMove.Strafe:
                    // A blocked archer steps to the side with a free line of shot (AvoidBlockedShot).
                    if (_strafeSide < 0 || (_strafeSide == 0 && Random.Range(0, 2) == 0))
                        _npcAiService.PlayAttackAni(NpcInstance, GetAnimName(VmGothicEnums.AnimationType.MoveL), _move,
                            _enemy);
                    else
                        _npcAiService.PlayAttackAni(NpcInstance, GetAnimName(VmGothicEnums.AnimationType.MoveR), _move,
                            _enemy);
                    break;
                case FightAiMove.Run:
                    _npcAiService.PlayAttackAni(NpcInstance, GetAnimName(VmGothicEnums.AnimationType.Move), _move,
                        _enemy);
                    break;
                case FightAiMove.Turn:
                case FightAiMove.TurnToHit:
                    _npcAiService.ExtAiTurnToNpcInFight(NpcInstance, _enemy, _fightTurnToleranceDegrees);
                    break;
                // Some attacks have no action. Therefore TryGetFightAiData() returns Nop as fallback.
                case FightAiMove.Nop:
                    break;
                // The chains of swings (Docs/adr/2026-12-22-npc-attack-chains.md): one swing per queued move, a swing
                // asked for in the combo window of the one before goes on from there (AttackPlayAni).
                case FightAiMove.AttackSide:
                case FightAiMove.AttackFront:
                case FightAiMove.AttackTriple:
                case FightAiMove.AttackWhirl:
                case FightAiMove.AttackMaster:
                    PlaySwings(GetSwings(_move));
                    break;
                case FightAiMove.Parry:
                    _npcAiService.PlayAttackAni(NpcInstance, GetAnimName(VmGothicEnums.AnimationType.AttackBlock),
                        _move, _enemy);
                    break;
                // No run-backwards loop exists in the assets; the parade jump-back is the closest match for both.
                case FightAiMove.RunBack:
                case FightAiMove.JumpBack:
                    _npcAiService.PlayAttackAni(NpcInstance, GetJumpBackAnimName(), _move, _enemy);
                    break;
                case FightAiMove.StandUp:
                    _npcAiService.ExtAiStandUp(NpcInstance);
                    break;
                // Wait durations relative to FightAiMove.Wait (0.2s); the original engine scales them similarly.
                case FightAiMove.WaitLonger:
                    _npcAiService.ExtAiWait(NpcInstance, 0.4f);
                    break;
                case FightAiMove.WaitExt:
                    _npcAiService.ExtAiWait(NpcInstance, 0.8f);
                    break;
                default:
                    Logger.LogError("No action for Ai_Attack() selected. Missing path in logic!", LogCat.Ai);
                    break;
            }
            
            IsFinishedFlag = true;
        }

        // The engine's swings of a fight move (OpenGothic FightAlgo::nextFromQueue): Attack = the front combo
        // (S_*ATTACK, continued part by part), AttackL/AttackR = the side swings (T_*ATTACKL/R).
        private static readonly VmGothicEnums.AnimationType[] _sideSwings =
            { VmGothicEnums.AnimationType.AttackL, VmGothicEnums.AnimationType.AttackR };
        private static readonly VmGothicEnums.AnimationType[] _frontSwingsLeft =
            { VmGothicEnums.AnimationType.AttackL, VmGothicEnums.AnimationType.Attack };
        private static readonly VmGothicEnums.AnimationType[] _frontSwingsRight =
            { VmGothicEnums.AnimationType.AttackR, VmGothicEnums.AnimationType.Attack };
        private static readonly VmGothicEnums.AnimationType[] _tripleSwingsFrontFirst =
        {
            VmGothicEnums.AnimationType.Attack, VmGothicEnums.AnimationType.AttackR,
            VmGothicEnums.AnimationType.AttackL
        };
        private static readonly VmGothicEnums.AnimationType[] _tripleSwingsSideFirst =
        {
            VmGothicEnums.AnimationType.AttackL, VmGothicEnums.AnimationType.AttackR,
            VmGothicEnums.AnimationType.Attack
        };
        private static readonly VmGothicEnums.AnimationType[] _whirlSwings =
        {
            VmGothicEnums.AnimationType.AttackL, VmGothicEnums.AnimationType.AttackR,
            VmGothicEnums.AnimationType.AttackL, VmGothicEnums.AnimationType.AttackR
        };
        private static readonly VmGothicEnums.AnimationType[] _masterSwings =
        {
            VmGothicEnums.AnimationType.AttackL, VmGothicEnums.AnimationType.AttackR,
            VmGothicEnums.AnimationType.Attack, VmGothicEnums.AnimationType.Attack,
            VmGothicEnums.AnimationType.Attack, VmGothicEnums.AnimationType.Attack
        };

        private static VmGothicEnums.AnimationType[] GetSwings(FightAiMove move)
        {
            return move switch
            {
                FightAiMove.AttackSide => _sideSwings,
                FightAiMove.AttackFront => Random.Range(0, 2) == 0 ? _frontSwingsLeft : _frontSwingsRight,
                FightAiMove.AttackTriple => Random.Range(0, 2) == 0 ? _tripleSwingsFrontFirst : _tripleSwingsSideFirst,
                FightAiMove.AttackWhirl => _whirlSwings,
                _ => _masterSwings
            };
        }

        /// <summary>
        /// Queues the swings of a fight move. Like the engine (OpenGothic Npc::implAttack), a side swing out of the
        /// weapon range is left out. The log names the MDS each swing plays from - an overlay's own swing (The
        /// Chronicles Of Myrtana's Humans_SpecialCombo_* kicks) shows there.
        /// </summary>
        private void PlaySwings(VmGothicEnums.AnimationType[] swings)
        {
            var isInWRange = _fightService.GetFightDistance(NpcContainer, _enemy.GetUserData()) <=
                             GetAttackRange(NpcContainer.IsSpellMonsterInMelee);
            var log = new System.Text.StringBuilder();
            foreach (var swing in swings)
            {
                if (swing != VmGothicEnums.AnimationType.Attack && !isInWRange)
                    continue;

                var name = GetSwingAnimName(swing);
                _npcAiService.PlayAttackAni(NpcInstance, name, FightAiMove.Attack, _enemy);
                if (log.Length > 0)
                    log.Append(", ");
                log.Append(name).Append(" (")
                    .Append(AnimationService.GetTrack(name, Props.MdsNameBase, Props.MdsNameOverlay) != null ? "found" : "-")
                    .Append(')');
            }

            Logger.Log($"[Attack] {NpcInstance.GetName(NpcNameSlot.Slot0)} {_move}: " +
                       (log.Length > 0 ? log.ToString() : "no swing - out of weapon range"), LogCat.Fight);
        }

        /// <summary>
        /// A side swing the model doesn't have is its front swing: Gothic's monsters and fist fighters only have
        /// S_FISTATTACK (the engine plays it for every swing of a fist fight), The Chronicles Of Myrtana gives some of
        /// them T_FISTATTACKL/R.
        /// </summary>
        private string GetSwingAnimName(VmGothicEnums.AnimationType swing)
        {
            if (swing == VmGothicEnums.AnimationType.Attack)
                return GetAnimName(swing);

            // Asked with the weapon mode: no fallback warning for a model without it.
            var fightMode = (VmGothicEnums.WeaponState)Vob.FightMode;
            var name = AnimationService.GetAnimationName(swing, NpcContainer, fightMode);
            if (AnimationService.GetTrack(name, Props.MdsNameBase, Props.MdsNameOverlay) != null)
                return name;
            if (fightMode != VmGothicEnums.WeaponState.Fist)
            {
                // Monsters with a weapon mode but fist animations (gobbos with a mace).
                name = AnimationService.GetAnimationName(swing, NpcContainer, VmGothicEnums.WeaponState.Fist);
                if (AnimationService.GetTrack(name, Props.MdsNameBase, Props.MdsNameOverlay) != null)
                    return name;
            }
            return GetAnimName(VmGothicEnums.AnimationType.Attack);
        }

        private float GetDistance()
        {
            return Vector3.Distance(NpcGo.transform.position, _enemy.GetUserData().Go.transform.position) -
                   _npcMonsterVolumina;
        }

        /// <summary>
        /// The engine's preferred attack distance (m) against the enemy, FightRangeDomain: both guilds' fight range
        /// bases + the weapon range (bows: reference bow range, spells: MaxMagRange). No minimum, like the engine.
        /// </summary>
        /// <param name="isMelee">A spell monster in melee bites with its fist range.</param>
        private float GetAttackRange(bool isMelee = false)
        {
            return _fightService.GetPreferredAttackDistance(NpcContainer, _enemy.GetUserData(), isMelee);
        }

        /// <summary>
        /// Short cut method
        /// </summary>
        private string GetAnimName(VmGothicEnums.AnimationType type)
        {
            return AnimationService.GetAnimationName(type, NpcContainer);
        }

        private string GetJumpBackAnimName()
        {
            // A fight without a weapon is a fist fight - its parade jump, not the plain jump back.
            var fightMode = (VmGothicEnums.WeaponState)Vob.FightMode;
            if (fightMode == VmGothicEnums.WeaponState.NoWeapon)
                fightMode = VmGothicEnums.WeaponState.Fist;

            return AnimationService.GetJumpBackAnimationName(fightMode);
        }
    }
}
