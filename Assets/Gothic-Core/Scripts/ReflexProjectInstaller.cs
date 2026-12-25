using Gothic.Core.Adapters.Coop;
using Gothic.Core.Adapters.Npc;
using Gothic.Core.Adapters.Vob;
using Gothic.Core.Creator;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Domain.Vobs;
using Gothic.Core.Manager;
using Gothic.Core.Services;
using Gothic.Core.Services.Achievements;
using Gothic.Core.Services.Caches;
using Gothic.Core.Services.Changelog;
using Gothic.Core.Services.Config;
using Gothic.Core.Services.Context;
using Gothic.Core.Services.Coop;
using Gothic.Core.Services.Culling;
using Gothic.Core.Services.Game;
using Gothic.Core.Services.Marvin;
using Gothic.Core.Services.Meshes;
using Gothic.Core.Services.Movement;
using Gothic.Core.Services.Npc;
using Gothic.Core.Services.Player;
using Gothic.Core.Services.StaticCache;
using Gothic.Core.Services.UI;
using Gothic.Core.Services.Vm;
using Gothic.Core.Services.Vobs;
using Gothic.Core.Services.World;
using Gothic.Services.UI;
using Reflex.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Gothic.Core
{
    public class ReflexProjectInstaller : MonoBehaviour, IInstaller
    {
        public static Container DIContainer;


        /// <summary>
        /// As of now, we have two scopes where we set up Service - DI. By default, Reflex always inherits every SceneScope from ProjectScope.
        /// But in our case, Scene World.scene requires us to inherit Player.scene as we e.g., inject Vobs with VR behaviour in this scene.
        /// But the VR injects are defined in Player.scene scope.
        ///
        /// Lookup path goes like this:
        /// * OtherScopes
        ///       ^^^
        /// * PlayerScope (VR/Flat)
        ///       ^^^
        /// * ProjectScope (Bootstrap)
        /// </summary>
        public void OverrideParent(Scene scene, ContainerBuilder builder)
        {
            // If we have the PlayerScope already registered, then inherit every new SceneScope from it.
            if (DIContainer.Name.StartsWith("Player"))
                builder.SetParent(DIContainer);
        }

        public void InstallBindings(ContainerBuilder containerBuilder)
        {
            SceneScope.OnSceneContainerBuilding += OverrideParent;
            containerBuilder.OnContainerBuilt += (container) => DIContainer = container;

            containerBuilder.AddSingleton(typeof(BootstrapService));
            containerBuilder.AddSingleton(typeof(GameStateService));
            containerBuilder.AddSingleton(typeof(GameLifecycleService));
            containerBuilder.AddSingleton(typeof(GameEndingService));
            
            containerBuilder.AddSingleton(typeof(UnityMonoService));
            containerBuilder.AddSingleton(typeof(ConfigService));
            containerBuilder.AddSingleton(typeof(FrameSkipperService));
            containerBuilder.AddSingleton(typeof(VmExternalService));
            containerBuilder.AddSingleton(typeof(VmService));
            containerBuilder.AddSingleton(typeof(PluginClockService));
            containerBuilder.AddSingleton(typeof(ContextInteractionService));
            containerBuilder.AddSingleton(typeof(ContextMenuService));
            containerBuilder.AddSingleton(typeof(ContextDialogService));
            containerBuilder.AddSingleton(typeof(ContextCoopService));
            containerBuilder.AddSingleton(typeof(CoopService));
            containerBuilder.AddSingleton(typeof(CoopNetworkService));
            containerBuilder.AddSingleton(typeof(ContextTextInputService));
            containerBuilder.AddSingleton(typeof(ContextScreenshotService));
            containerBuilder.AddSingleton(typeof(ContextTradeService));
            containerBuilder.AddSingleton(typeof(ContextGameVersionService));
            containerBuilder.AddSingleton(typeof(ContextMeleeDamageRuleService));
            containerBuilder.AddSingleton(typeof(ContextRangedCombatService));
            containerBuilder.AddSingleton(typeof(ContextSoundRangeService));
            containerBuilder.AddSingleton(typeof(ContextHeroBlockService));

            containerBuilder.AddSingleton(typeof(NpcMeshCullingService));
            containerBuilder.AddSingleton(typeof(VobMeshCullingService));
            containerBuilder.AddSingleton(typeof(VobSoundCullingService));
            containerBuilder.AddSingleton(typeof(SpeechToTextService));
            containerBuilder.AddSingleton(typeof(GameTimeService));
            containerBuilder.AddSingleton(typeof(MeshService));
            containerBuilder.AddSingleton(typeof(AnimationService));

            // Vob
            containerBuilder.AddSingleton(typeof(VobService));
            containerBuilder.AddSingleton(typeof(CutsceneCameraService));
            containerBuilder.AddSingleton(typeof(TouchDamageService));
            containerBuilder.AddSingleton(typeof(MobInteractionService));
            containerBuilder.AddSingleton(typeof(MobLockService));
            containerBuilder.AddSingleton(typeof(MobAnimationService));
            containerBuilder.AddSingleton(typeof(ParticleService));
            
            // Player
            containerBuilder.AddSingleton(typeof(DialogService));
            containerBuilder.AddSingleton(typeof(PlayerService));
            containerBuilder.AddSingleton(typeof(TradeService));
            
            // NPC
            containerBuilder.AddSingleton(typeof(NpcService));
            containerBuilder.AddSingleton(typeof(NpcLookService));
            containerBuilder.AddSingleton(typeof(NpcRandomAniService));
            containerBuilder.AddSingleton(typeof(NpcAiService));
            containerBuilder.AddSingleton(typeof(HeroPerceptionService));
            containerBuilder.AddSingleton(typeof(NpcHelperService));
            containerBuilder.AddSingleton(typeof(NpcRoutineService));
            containerBuilder.AddSingleton(typeof(NpcInventoryService));
            containerBuilder.AddSingleton(typeof(PickpocketService));
            containerBuilder.AddSingleton(typeof(FightService));
            containerBuilder.AddSingleton(typeof(NpcWaterService));
            containerBuilder.AddSingleton(typeof(NpcNavMeshService));
            containerBuilder.AddSingleton(typeof(ProjectileService));
            containerBuilder.AddSingleton(typeof(Services.Audio.GroundSoundService));
            containerBuilder.AddSingleton(typeof(Services.Audio.ItemImpactService));
            containerBuilder.AddSingleton(typeof(DocService));
            containerBuilder.AddSingleton(typeof(Gothic.Core.Services.Inventory.StackSplitService));
            containerBuilder.AddSingleton(typeof(Gothic.Core.Services.Inventory.ItemUseService));
            containerBuilder.AddSingleton(typeof(Gothic.Core.Services.Inventory.InventoryTransferService));
            containerBuilder.AddSingleton(typeof(NpcBurnService));

            // Adapter factories: Services and Domain create these adapters through their Core interface only.
            containerBuilder.AddSingleton(typeof(ProjectileFactory), typeof(IProjectileFactory));
            containerBuilder.AddSingleton(typeof(VisualFxLightFactory), typeof(IVisualFxLightFactory));
            containerBuilder.AddSingleton(typeof(NpcJumpFallFactory), typeof(INpcJumpFallFactory));
            containerBuilder.AddSingleton(typeof(NpcBurnEffectFactory), typeof(INpcBurnEffectFactory));
            containerBuilder.AddSingleton(typeof(MobAnimatorFactory), typeof(IMobAnimatorFactory));
            containerBuilder.AddSingleton(typeof(CoopNpcPresenter), typeof(ICoopNpcPresenter));

            // Caches
            containerBuilder.AddSingleton(typeof(ResourceCacheService));
            containerBuilder.AddSingleton(typeof(VmCacheService));
            containerBuilder.AddSingleton(typeof(MultiTypeCacheService));
            containerBuilder.AddSingleton(typeof(TextureCacheService));
            containerBuilder.AddSingleton(typeof(ItemIconService));
            containerBuilder.AddSingleton(typeof(ImageFileCacheService));
            containerBuilder.AddSingleton(typeof(MorphMeshCacheService));
            containerBuilder.AddSingleton(typeof(NpcArmorPositionCacheService));
            containerBuilder.AddSingleton(typeof(StaticCacheService));

            // World
            containerBuilder.AddSingleton(typeof(LoadingService));
            containerBuilder.AddSingleton(typeof(WayNetService));
            containerBuilder.AddSingleton(typeof(SurroundingsBuildService));
            containerBuilder.AddSingleton(typeof(SaveGameService));
            containerBuilder.AddSingleton(typeof(StoryService));
            containerBuilder.AddSingleton(typeof(StationaryLightsService));
            containerBuilder.AddSingleton(typeof(WindService));
            containerBuilder.AddSingleton(typeof(FireService));
            containerBuilder.AddSingleton(typeof(MobRoutineService));
            containerBuilder.AddSingleton(typeof(PhysicsService));
            containerBuilder.AddSingleton(typeof(RoomService));
            containerBuilder.AddSingleton(typeof(LedgeService));
            containerBuilder.AddSingleton(typeof(HeroFallService));
            containerBuilder.AddSingleton(typeof(HeroSlideService));
            containerBuilder.AddSingleton(typeof(HeroBodyService));

            // Misc
            containerBuilder.AddSingleton(typeof(AudioService));
            containerBuilder.AddSingleton(typeof(VideoService));
            
            // Meshes
            containerBuilder.AddSingleton(typeof(TextureService));
            containerBuilder.AddSingleton(typeof(DynamicMaterialService));

            // UI
            containerBuilder.AddSingleton(typeof(FontService));
            containerBuilder.AddSingleton(typeof(ScriptScreenService));
            containerBuilder.AddSingleton(typeof(ScriptLogPageService));
            containerBuilder.AddSingleton(typeof(UIEventsService));
            containerBuilder.AddSingleton(typeof(LocalizationService));
            containerBuilder.AddSingleton(typeof(ColorVisionService));

            // Marvin
            containerBuilder.AddSingleton(typeof(MarvinService));
            containerBuilder.AddSingleton(typeof(MarvinCommandService));
            containerBuilder.AddSingleton(typeof(MarvinDevService));

            // Achievements
            containerBuilder.AddSingleton(typeof(AchievementService));

            // In-game Changelog
            containerBuilder.AddSingleton(typeof(ChangelogService));

            // FIXME - Need to be migrated to a Service!
            containerBuilder.AddSingleton(typeof(VobInitializerDomain));
            containerBuilder.AddSingleton(typeof(StationaryLightsService));
            containerBuilder.AddSingleton(typeof(SkyService));
            containerBuilder.AddSingleton(typeof(BarrierService));
            containerBuilder.AddSingleton(typeof(LoadingService));
        }
    }
}
