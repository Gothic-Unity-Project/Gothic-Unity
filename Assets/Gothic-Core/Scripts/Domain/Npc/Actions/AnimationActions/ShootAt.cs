using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services.Npc;
using Reflex.Attributes;
using ZenKit.Daedalus;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc.Actions.AnimationActions
{
    /// <summary>
    /// AI_ShootAt: one shot of the drawn bow or crossbow at the target (Instance0) - the shoot animation, the arrow
    /// (ProjectileService, like an archer's shot in a fight) when it ends. Scripted scenes draw and aim first
    /// (AI_ReadyRangedWeapon, AI_AimAt): The Chronicles Of Myrtana's Till shoots at the hero. Without a drawn ranged
    /// weapon nothing happens.
    /// </summary>
    public class ShootAt : AbstractAnimationAction
    {
        [Inject] private readonly ProjectileService _projectileService;

        private NpcContainer Target => Action.Instance0?.GetUserData();

        private string _animName;
        private bool _hasShot;

        public ShootAt(AnimationAction action, NpcContainer npcContainer) : base(action, npcContainer)
        {
        }

        public override void Start()
        {
            var weaponState = (VmGothicEnums.WeaponState)Vob.FightMode;
            if (weaponState is not (VmGothicEnums.WeaponState.Bow or VmGothicEnums.WeaponState.CBow) ||
                Target?.Go == null)
            {
                Logger.LogWarning($"[AI_ShootAt] {NpcInstance.GetName(NpcNameSlot.Slot0)}: no drawn bow/crossbow " +
                                  $"({weaponState}) or no target in the world - no shot.", LogCat.Fight);
                IsFinishedFlag = true;
                return;
            }

            // The rotation is AI_AimAt's (queued before), like the engine: the shot doesn't turn.
            _animName = AnimationService.GetAnimationName(VmGothicEnums.AnimationType.Attack, NpcContainer);
            if (!PrefabProps.AnimationSystem.PlayAnimation(_animName))
            {
                Shoot();
                IsFinishedFlag = true;
                return;
            }
            ActionEndEventTime = PrefabProps.AnimationSystem.GetAnimationDuration(_animName);
        }

        protected override void AnimationEnd()
        {
            Shoot();
            base.AnimationEnd();
        }

        public override void StopImmediately()
        {
            // Interrupted (Npc_ClearAIQueue, a hit): no arrow.
            _hasShot = true;
            base.StopImmediately();
        }

        private void Shoot()
        {
            if (_hasShot)
                return;
            _hasShot = true;

            var target = Target;
            if (target?.Go == null || target.IsDown())
                return;
            if (!_projectileService.ShootAtTarget(NpcContainer, target))
                Logger.LogWarning($"[AI_ShootAt] {NpcInstance.GetName(NpcNameSlot.Slot0)} has no ranged weapon or " +
                                  "ammo - no arrow.", LogCat.Fight);
        }
    }
}
