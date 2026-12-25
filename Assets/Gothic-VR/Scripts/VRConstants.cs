using UnityEngine;

namespace Gothic.VR
{
    public static class VRConstants
    {
        // Co-op: the other player's body (CoopAvatarView), loaded from the VR resources.
        public const string CoopAvatarPrefab = "Prefabs/Coop/CoopAvatar";

        public static class IniNames
        {
            // Accessibility
            public const string SitStand = "sitStand";
            public const string HeightOffset = "heightOffset";
            public const string MoveDirection = "moveDirection";
            public const string RotationType = "rotationType";
            public const string SnapRotationAmount = "snapRotationAmount";
            public const string SmoothRotationSpeed = "smoothRotationSpeed";
            public const string SmoothSpectator = "smoothSpectator";

            // The favorites ring's size: a 0...1 slider value like heightOffset, MinRingZoom...MaxRingZoom (set with
            // the right stick while the ring is open, or in the menu).
            public const string FavoritesRingZoom = "favoritesRingZoom";

            // VrLedgeClimbMode: 0 = pull yourself up, 1 = fade onto the ledge.
            public const string LedgeClimbMode = "ledgeClimbMode";

            // VrHeroFallMode: knocked out, dead or asleep - 0 = the view goes down with the hero's body, 1 = fade.
            public const string HeroFallMode = "heroFallMode";

            // Immersion
            public const string Microphone = "microphone";

            // 1 = hands stop at walls and push objects (VrPhysicsHand), 0 = hands follow the controllers directly.
            public const string PhysicalHands = "physicalHands";

            // VrHeroLandingView: after a deep fall the body lies and gets up - 0 = the camera stays at the head,
            // 1 = the view goes down and up with the body.
            public const string HeroLandingView = "heroLandingView";

            // 1 = the hero's own fists are the VR hands (with the VR hero body, default), 0 = the VR hand models.
            public const string HeroHands = "heroHands";
            // 1 = both hands on a melee weapon and both triggers held parry like Gothic (VRContextHeroBlockService),
            // 0 = no blocking.
            public const string HeroBlock = "heroBlock";
            // 1 = a block covers only what the hero looks at (Melee.BlockConeHalfAngle, default), 0 = every side.
            public const string DirectionalBlock = "directionalBlock";
            // 1 = an unconscious NPC is finished off by a stab kept in the body (default), 0 = by any hit.
            public const string StabFinish = "stabFinish";
            // 1 = a swing while the weapon recovers from the last attack is a weak attack (Gothic's weak hit, default),
            // 0 = it does nothing (VrWeaponAttackDomain).
            public const string RecoverySwing = "recoverySwing";
            // 1 = the weapon stops for a moment where it hit an NPC (Melee.HitStopSeconds, default), 0 = it doesn't.
            public const string HitStop = "hitStop";
            // 1 = a melee weapon has its weight in the hand, easier to hold the stronger the hero is (default),
            // 0 = weightless.
            public const string WeaponWeight = "weaponWeight";
            // 1 = a crossbow is reloaded by pulling its string (default), 0 = by itself.
            public const string CrossbowReload = "crossbowReload";
            // 1 = a scroll is used up by its cast like in Gothic (default), 0 = scrolls are cast forever.
            public const string ScrollsSingleUse = "scrollsSingleUse";
            // 1 = projectile spells (firebolt, ...) are thrown with a swing (default), 0 = they are cast like other spells.
            public const string ThrowableSpells = "throwableSpells";
            // 1 = the favorites ring opens with the gesture (both hands up, both triggers), 0 = off.
            public const string FavoritesRing = "favoritesRing";
            // 1 = G2: sneaking, NPCs whose pickpocket dialog option would show carry a purse; grabbing it is that
            // option (default), 0 = G2 only has the dialog. G1's purse is the engine's steal window, always on.
            public const string PickpocketPurse = "pickpocketPurse";
            // VrLedgeHint: 0 = off (hand half closes and ticks), 1 = glow (and a strip on the lip glows).
            public const string LedgeHints = "ledgeHints";

            // 0 = like Gothic, no ledge can be grabbed while falling (default), 1 = it can, with the normal reach.
            public const string LedgeGrabFalling = "ledgeGrabFalling";

            // 1 = backpack in one hand + item in the other shows the item's Gothic inventory text (VRItemDetailsPopup).
            public const string ItemDetailsPopup = "itemDetailsPopup";
            // 1 = the held backpack's opening pulls nearby world items and stores them (VRBackpackVacuum).
            public const string BackpackVacuum = "backpackVacuum";
            // 1 = loot backpacks of dead NPCs and lidless containers show a "Take all" button (VRBackpack).
            public const string LootTakeAll = "lootTakeAll";

            // 0 = off, 1 = light, 2 = strong: the edges of the view darken while the stick moves or turns the player.
            public const string MoveVignette = "moveVignette";

            // 0 = normal, 1 = large, 2 = larger: size of subtitles and dialog choices.
            public const string TextSize = "textSize";

            // ColorVisionMode: 0 = normal, 1 = red-weak, 2 = green-weak, 3 = blue-weak.
            public const string ColorVision = "colorVision";

            // Controls (VrControlLayout)
            // 0 = right-handed, 1 = left-handed (the controllers' tasks swapped).
            public const string ControllerHand = "controllerHand";

            // 0 = lower button, 1 = upper button, 2 = stick click. Crouching takes the other button.
            public const string JumpButton = "jumpButton";

            // 0 = upper button, 1 = lower button, 2 = menu button.
            public const string MenuButton = "menuButton";
        }

        public const string IniSectionAccessibility = "GOTHIC_VR_ACCESSIBILITY";

        public const string IniSectionImmersion = "GOTHIC_VR_IMMERSION";

        public const string IniSectionControls = "GOTHIC_VR_CONTROLS";

        // 0...10 Ini values
        public const int SmoothRotationSettingAmount = 10;

        // e.g. Ini value of 3 == SmoothTurnSpeedPerSetting * 3
        public const int SmoothRotationMinSpeed = 5;
        public const int SmoothRotationMaxAdditionalSpeed = 90;
        public const float SmoothRotationDefaultValue = 0.5f;

        public const int SnapRotationDefaultValue = 2; // Element index==3
        public const int SnapRotationAmountSettingTickAmount = 5;

        // Height offset slider: 0...1 Ini value, 0.5 == no offset. 40 steps from -1m to +1m, i.e. 5cm each.
        public const int HeightOffsetSettingAmount = 40;
        public const float HeightOffsetMaxMeters = 1f;
        public const float HeightOffsetDefaultValue = 0.5f;

        // Favorites ring zoom: the ring's radius factor (1 = normal), 30 slider steps of 0.05 (Min to MaxRingZoom).
        public const float FavoritesRingZoomDefaultValue = 1f;
        public const int FavoritesRingZoomSettingAmount = 30;

        public const int FavoritesRingDefaultValue = 1;

        public const int PickpocketPurseDefaultValue = 1;

        public const int PhysicalHandsDefaultValue = 1;

        public const int HeroHandsDefaultValue = 1;

        public const int HeroBlockDefaultValue = 1;

        public const int DirectionalBlockDefaultValue = 1;

        public const int StabFinishDefaultValue = 1;

        public const int RecoverySwingDefaultValue = 1;

        public const int HitStopDefaultValue = 1;

        public const int WeaponWeightDefaultValue = 1;

        public const int CrossbowReloadDefaultValue = 1;

        public const int ThrowableSpellsDefaultValue = 1;

        public const int LedgeClimbModeDefaultValue = 0;
        public const int HeroFallModeDefaultValue = 0;
        public const int HeroLandingViewDefaultValue = 0;
        public const int LedgeHintsDefaultValue = 1;
        public const int LedgeGrabFallingDefaultValue = 0;

        public const int ItemDetailsPopupDefaultValue = 1;
        public const int BackpackVacuumDefaultValue = 1;
        public const int LootTakeAllDefaultValue = 1;

        public const int MoveVignetteDefaultValue = 0;

        public const int TextSizeDefaultValue = 0;

        public const int ColorVisionDefaultValue = 0;

        public const int ControllerHandDefaultValue = 0;
        public const int JumpButtonDefaultValue = 0;
        public const int MenuButtonDefaultValue = 0;

        // Scale of subtitles and dialog choices per textSize value.
        private static readonly float[] _textSizeScales = { 1f, 1.25f, 1.5f };

        public static float GetTextScale(int textSize)
        {
            return _textSizeScales[System.Math.Clamp(textSize, 0, _textSizeScales.Length - 1)];
        }

        public static float SpectatorSmoothingNone = 0.0f;
        public static float SpectatorSmoothingLow = 0.02f;
        public static float SpectatorSmoothingMedium = 0.08f;
        public static float SpectatorSmoothingHigh = 0.15f;

        // Distance grab (Xri backend, far ray of both hands). HVR: HVRForceGrabber.MaxRayCastDistance = 10.
        // Max distance in meters between hand and object to highlight and pull it.
        public const float DistanceGrabMaxDistance = 5f;

        // Cone angle in degrees of the far ray. The wider, the less precisely you need to point at an object.
        public const float DistanceGrabConeAngle = 3f;

        // Render queue of the VR hands and the hero's arms while a menu or dialog wants the hands on top: after the
        // on-top UI (UiOnTop-Text: 3901). VRHandsOnTop and VrHeroHands.
        public const int HandsOnTopRenderQueue = 3950;

        // Gothic's full swing trail right in front of the eyes on every swing is too much in VR - half of it
        // (TextureService.WeaponTrailOpacity, 1 = Gothic).
        public const float WeaponTrailOpacity = 0.5f;

        // How high (m) a normal jump lifts the VR hero (GothicJumpProvider, the lower bound of every jump). The rig
        // prefab's XRI jumpHeight 0.46 is a force unit, not metres - it lifted him only ~0.3 m.
        public const float HeroNormalJumpRise = 1f;

        /// <summary>
        /// VR melee tunables: hero fists, blocking and the stab finish. Serialized prefab fields stay on the prefab.
        /// </summary>
        public static class Melee
        {
            // Jump back (VrHeroJumpBackDomain): the move stick counts as pulled back from this far down, within this
            // angle (degrees) of straight back.
            public const float JumpBackMinStick = 0.6f;
            public const float JumpBackMaxStickAngle = 30f;

            // Fist punch: hand speed (m/s, IVrInput controller velocity in tracking space) needed to hit. Weapon
            // swings have their own thresholds (VRPlayerWeaponInteraction prefab fields, VrSwingSampler).
            public const float FistPunchVelocity = 2f;

            // Seconds before the same fist can hit again.
            public const float FistPunchCooldownSeconds = 0.5f;

            // A fist that reached the punch speed this many seconds before its knuckles touch an NPC still hits: the
            // physical hand stops at the body, so the knuckles often reach the head only after the swing slowed down.
            public const float FistPunchAfterSwingSeconds = 0.3f;

            // Seconds between tries to find the fist hitbox while it is missing.
            public const float FistHitboxRetrySeconds = 2f;

            // Seconds a weapon recovers after an attack: Gothic's time until its next side attack can start - the start
            // of the combo window (DEF_WINDOW) of t_1hAttackL (frame 15) and t_2hAttackL (frame 18) in HUMANS.MDS at
            // 25 fps. Read once, fixed: weapon skill doesn't change them.
            public const float OneHandedRecoverySeconds = 0.6f;
            public const float TwoHandedRecoverySeconds = 0.72f;

            // A blade that touched an NPC this many seconds before its swing counted as one still hits it: a swing is
            // recognized near its end (VrSwingSampler), the blade can pass through the body before.
            public const float ContactBeforeSwingSeconds = 0.3f;

            // Seconds without a swing before the next one counts as new: a swing flickering in and out of the
            // thresholds stays one attack.
            public const float SwingReArmSeconds = 0.1f;

            // Friendly fire (Docs/adr/2026-12-22-vr-friendly-fire-companions-only.md): a weapon or fist touching the
            // hero's companion or summon in a fight (FightService.IsFriendInHeroFight) waits this long. An enemy hit
            // by the same swing or punch meanwhile drops it. Nobody else is ever held.
            public const float SparedContactHoldSeconds = 0.15f;

            // A spared hit's vibration (VrHapticPreset.Contact): a light bump, not a hit.
            public const float SparedHitAmplitude = 0.3f;

            // Block: an NPC's hit is blocked while he is within this angle (degrees, to either side) of where the hero
            // looks. From the sides and behind it hits (option directionalBlock).
            public const float BlockConeHalfAngle = 60f;

            // Hit-stop: seconds the weapon stays where it hit an NPC (full / weak hit), then the seconds it blends back
            // into the hand.
            public const float HitStopSeconds = 0.07f;
            public const float WeakHitStopSeconds = 0.04f;
            public const float HitStopBlendSeconds = 0.06f;

            // Weapon weight (VrWeaponWeightDomain.GetHandStrength): a hero who meets the requirement holds the weapon
            // against gravity and can still swing it at RefSwingAcceleration (rad/s²: 120 degrees in 0.25 s, speeding
            // up and braking, about 4 * 2.1 / 0.25²) times SwingMargin - whatever the weapon, a faster swing lags.
            // Below it the hold is his share of the requirement (at least MinStrengthShare, under 1 it sinks); the
            // swing fades out from the requirement down to SwingBlendStartShare. Two hands have a lever:
            // TwoHandsHoldFactor times as much.
            public const float RefSwingAcceleration = 134f;
            public const float SwingMargin = 1.2f;
            public const float SwingBlendStartShare = 0.8f;
            public const float TwoHandsHoldFactor = 5f;
            // A two-handed weapon in one hand: the share of the hand's strength that is left for it.
            public const float TwoHandedInOneHandShare = 0.4f;
            public const float MinStrengthShare = 0.35f;

            // Stab finish: hand speed (m/s) along the blade for a stab, and the share of the whole speed along it.
            public const float StabThrustSpeed = 1.2f;
            public const float StabThrustAlignment = 0.85f;

            // Stab finish: seconds the blade has to stay in the body to kill, and the seconds between hold pulses.
            public const float StabHoldSeconds = 2f;
            public const float StabHoldPulseSeconds = 1f;

            // Stab finish: meters back out of the body (against the tip) / sideways that let go.
            public const float StabMaxPullBackDistance = 0.15f;
            public const float StabMaxSidewaysDistance = 0.25f;

            /// <summary>
            /// How a held weapon's weight feels (VrHeldItemWeight, VrItemWeightSimulation). The solver's own limits
            /// stay in those classes.
            /// </summary>
            public static class Weight
            {
                // Degrees the weight can turn the item out of the hand - about what a wrist bends.
                public const float MaxTilt = 35f;

                // The hand only shows the weight a little, it stays the player's: pulled the way the item hangs (m per
                // m the item's direction is off, and the most) and turned with it (a share of the tilt, and the most
                // in degrees).
                public const float HandPullShare = 0.06f;
                public const float MaxHandPull = 0.03f;
                public const float HandTiltShare = 0.3f;
                public const float MaxHandTilt = 10f;

                // How fast (1/s) what is left of the way to the hand is closed while the hand is strong enough.
                public const float FollowRate = 25f;
                // The share of the hand's torque that is always left to brake: the item still comes to rest.
                public const float MinBrakeShare = 0.15f;
                // 1/s the item's swing is damped while the hand is weaker than its pull, faded in by how much weaker:
                // it sags to where the hand holds it instead of bobbing around that by up to 30 degrees.
                public const float WeakHandDamping = 50f;
                // How much of the hand's acceleration the item feels. The tracked hand has no weight in it: all of it
                // made the head lash around.
                public const float InertiaShare = 0.5f;
                // Seconds the hand's acceleration is measured over (tracking jitter is no acceleration), and the most
                // (m/s2) the item feels of it.
                public const float AccelerationSeconds = 0.04f;
                public const float MaxGripAcceleration = 40f;
            }
        }

        /// <summary>
        /// VR ranged tunables: bows (VrBowMeshCalibration) and crossbows (VRCrossbow).
        /// </summary>
        public static class Ranged
        {
            // Bow: a mesh whose limb tips are closer than this (m) is no bow to draw.
            public const float BowMinLength = 0.1f;

            // Bow: the max draw (m) is this share of the bow's length, clamped to the range below.
            public const float BowDrawPerLength = 0.55f;
            public const float BowMinDraw = 0.45f;
            public const float BowMaxDraw = 0.72f;

            // Crossbow: seconds it reloads by itself with the Immersion option "Crossbow" (crossbowReload) off.
            public const float CrossbowReloadSeconds = 1.5f;

            // Crossbow burst (a crossbow script with range > 1, ProjectileService.GetBurstShots): seconds between the
            // bolts of one trigger press.
            public const float CrossbowBurstIntervalSeconds = 0.15f;
        }

        /// <summary>
        /// VR magic tunables: instant spells (VRRuneCaster) and thrown spells (VRSpellThrow).
        /// </summary>
        public static class Magic
        {
            // Seconds an instant spell (G2 summons, fire rain, transformations, heal...) glows in the hand before it
            // goes off - to enjoy the effects. 0 = at once like the engine. Throwable spells aren't affected.
            public const float MinSpellCastSeconds = 2f;

            // Speed of thrown spells relative to the spell's own speed (VISUALFX emTrjEaseVel) - 1 = engine speed;
            // 1.25 felt right in VR (a full swing at 1 was a little weak).
            public const float SpellThrowSpeedMultiplier = 1.25f;

            // Hand speed (m/s) of a full spell throw. Slower swings throw weaker and arc down - at 3 m/s a light flick
            // was already a strong throw.
            public const float SpellThrowFullSwingSpeed = 6f;

            // Swing factor (hand speed / SpellThrowFullSwingSpeed) is capped here, so a wild swing throws at most 1.5x
            // the spell's speed. Self-tuned for VR: faster than that overshoots and feels out of control.
            public const float MaxSwingFactor = 1.5f;

            // Seconds of hand movement the throw velocity is averaged over. Self-tuned for VR: short enough to catch the
            // flick at release, long enough to smooth out the tracking jitter.
            public const float HandVelocityWindow = 0.1f;

            // Minimum swing factor for a throw to home on NPCs (and ignore gravity). Self-tuned for VR: weaker swings
            // just arc down instead of being pulled to a target.
            public const float MinHomingSwingFactor = 0.5f;

            // Minimum hand speed (m/s) to take the swing as the throw direction; slower drops the spell straight down.
            // Self-tuned for VR: below this the hand direction is just noise.
            public const float MinThrowDirectionSpeed = 0.2f;

            // Minimum speed (m/s) of a thrown spell, so a throw without a swing still leaves the hand and falls.
            // Self-tuned for VR (the engine has no such drop).
            public const float DroppedSpellSpeed = 0.1f;

            // Half angle (degrees) of the cone around the throw direction in which a homing spell picks an NPC.
            // Self-tuned for VR: helps aiming without taking it away - Gothic's focus targeting is much wider.
            public const float HomingConeDegrees = 12f;

            // How fast (degrees/s) a homing spell turns toward its target. Self-tuned for VR: a clear curve without
            // making the spell chase around corners.
            public const float HomingDegreesPerSecond = 90f;

            // Throw range (m) at least; the spell's own emTrjTargetRange (e.g. Fireball: 20) is raised to it.
            // Self-tuned for VR: the hand throws at long distances, vanilla ranges ended too early.
            public const float DefaultThrowRange = 30f;

            // Lock-on (VrSpellLockDomain): swing factor a locked throw has at least, so a gentle release still arrives.
            // Self-tuned for VR: 0.6 of the full-swing speed reaches 30 m before the lock's target walks far.
            public const float MinLockedSwingFactor = 0.6f;

            // Lock-on: seconds between two sight checks to the locked target (one ray each).
            public const float LockSightCheckSeconds = 0.2f;

            // Lock-on: seconds the target may be out of sight before the lock breaks (a tree passing in between
            // doesn't break it).
            public const float LockLostSightSeconds = 1f;

            // Lock-on: the lock breaks beyond the throw range times this, so it doesn't flicker at the edge.
            public const float LockRangeHysteresis = 1.1f;

            // Lock-on: the locked NPC's focus brightness (VRFocus) - brighter than a hovered NPC
            // (ShaderPropertyFocusBrightnessNpcValue), so it stands out at range and among hovered NPCs. Self-tuned.
            public const float LockFocusBrightness = 4f;

            // Lock-on: farther than this (m) the locked NPC's name grows with the distance, so it reads as large as
            // at this distance - the hover name is sized for a hand's reach, the lock reaches DefaultThrowRange.
            public const float LockNameFullSizeDistance = 4f;

            // Spell targeting (VRPlayerService.GetSpellTarget): radius (m) of the sphere cast along the rune hand's aim
            // ray - an NPC a bit beside the ray is still found at range. Self-tuned.
            public const float SpellTargetCastRadius = 0.3f;

            // Spell targeting: the sight ray to the found NPC ends this far (m) in front of its surface.
            public const float SpellTargetSurfaceTolerance = 0.05f;

            // Telekinesis preview (VRTelekinesisPreview): while the spell is drawn, item names within this radius (m)
            // around the head show faintly - "you see items better from afar". Pulling still needs the hand's hover.
            public const float TelekinesisPreviewRadius = 15f;

            // Telekinesis preview: seconds between two scans (4 Hz) - an overlap query, not a per-frame scan.
            public const float TelekinesisPreviewInterval = 0.25f;

            // Telekinesis preview: at most this many names at once (the nearest in view).
            public const int TelekinesisPreviewMaxNames = 8;

            // Telekinesis preview: only items within this angle (degrees) of the view direction.
            public const float TelekinesisPreviewViewAngle = 50f;

            // Telekinesis preview: the name's alpha and size relative to a hover's - fainter and smaller, so a
            // previewed item reads apart from the hovered one (which also gets brighter). Self-tuned.
            public const float TelekinesisPreviewNameAlpha = 0.45f;
            public const float TelekinesisPreviewNameScale = 0.75f;

            // Telekinesis preview: the sight ray to an item ends this far (m) in front of it - more than
            // SpellTargetSurfaceTolerance, as items lie on tables and shelves that would hide them.
            public const float TelekinesisPreviewSightTolerance = 0.15f;

            // A spell aimed at doors and chests (The Chronicles Of Myrtana's pick-lock, VRRuneCaster) takes the locked
            // one the head looks at or the rune hand points at within this half angle (degrees), or the spell's
            // targetCollectAzi if that is wider. Self-tuned for VR: a hand points less exactly than Gothic's focus.
            public const float SpellMobFocusMinAngle = 30f;

            // ...within the spell's targetCollectRange, this far (m) if it has none.
            public const float SpellMobFocusDefaultRange = 5f;
        }

        /// <summary>
        /// VR swim values. Deliberately not the guild's water depths (GetWaterDepthKnee/Chest from Daedalus): those
        /// decide whether the hero walks, wades or swims (VRSwimDive). The values here only decide how the VR hero body
        /// looks in the water (VrHeroSwimPose), how far VRSwimDive looks for the surface and how fast he moves in it.
        /// </summary>
        public static class Swim
        {
            // Water at least this deep (m, bottom to surface) and the feet off the bottom: the VR hero body swims, even
            // while the hero's swim state flickers at the surface (chest -> knee deep for a moment = walking).
            public const float BodySwimWaterDepth = 1.1f;

            // The feet at least this far (m) above the bottom count as floating (the body swims, doesn't stand).
            public const float BodyFloatAboveBottom = 0.15f;

            // VRSwimDive: the ray for the water surface goes this far (m) past the guild's chest depth, so the surface
            // is still found when the player is a bit deeper than chest deep.
            public const float WaterSurfaceRayBuffer = 2f;

            // VRSwimDive: wading, swimming and diving move (stick and sprint alike) at this share of the hero's land
            // walk speed without the speed potion (VRHeroSpeedService.GetOverrideSpeeds).
            public const float WaterWalkSpeedShare = 0.5f;
        }

        /// <summary>
        /// The VR hero's speeds on land (VrHeroSpeeds, read from his walk, run and sneak loops by VrHeroLocomotion).
        /// </summary>
        public static class Movement
        {
            // Walk and run go this much faster than Gothic's own loops (author's choice after a playtest: at 1x the
            // hero felt slow in VR). The loops play faster by as much, so the feet still match the ground. Sneaking
            // stays.
            public const float WalkRunFactor = 1.4f;

            // Gothic's speed potion (HUMANS_SPRINT.MDS) without a run loop of its own: half again as fast.
            public const float SpeedPotionFactor = 1.5f;
        }

        /// <summary>
        /// The VR favorites ring (VRFavoritesRing, its slot views and spells, VrFavoritesGestureDomain): sizes in
        /// meters, times in seconds. Self-tuned for VR.
        /// </summary>
        public static class DocReader
        {
            // World size of the open pages' longer side (m).
            public const float PagesSize = 0.6f;
            // How far the reading hand reaches into the pages from their lower outer corner (m).
            public const float CornerInset = 0.06f;
            // Distance of the pages behind the reading hand, seen from the eyes (m).
            public const float BehindHand = 0.03f;
        }

        public static class FavoritesRing
        {
            // Meters the hands must be above the eyes for the gesture.
            public const float GestureHeightAboveEyes = 0.1f;

            // Seconds both triggers are held for the open/close gesture. 1 s felt long with the arms up.
            public const float GestureSeconds = 0.5f;

            // A broken gesture shorter than this (s) keeps the hold time.
            public const float GestureGraceSeconds = 0.2f;

            // Seconds the front spell rests before its effect preview shows.
            public const float PreviewSeconds = 1f;

            // The ring's radius (m) before zoom and the around-player scale.
            public const float RingRadius = 0.28f;

            // Scale of the slot a hand is at.
            public const float HoverScale = 1.4f;

            // Meters a hand may be from a slot to hover it.
            public const float HoverDistance = 0.09f;

            // A held item closer than this to a slot (any part of it - a sword's blade, not its grip in the hand).
            public const float PutInDistance = 0.1f;

            // Let go this long after the held item touched a slot still puts it in.
            public const float PutInGraceSeconds = 0.2f;

            // Meters a hand moves with the trigger held before it turns the carousel.
            public const float DragStartDistance = 0.03f;

            // Degrees per second the carousel turns when stepped.
            public const float SpinSpeed = 30f;

            // World scale of a slot's name label.
            public const float LabelWorldScale = 0.013f;

            // The ring circles the player at eye level, 2.2 times the size (radius
            // ~0.6 m) - the slot looked at is the selected one.
            public const float AroundPlayerScale = 2.2f;

            // An item grabbed out of the ring that no hand ended up holding after this goes back.
            public const float TakeTimeoutSeconds = 1f;

            // Stacks: grip held at the slot this long takes more - first TransferStartRate per second, doubling every
            // second. The hand this far from the slot ends it.
            public const float TransferDelaySeconds = 1.5f;

            // Stack transfer: items per second at the start.
            public const float TransferStartRate = 2f;

            // Stack transfer: items per second at most.
            public const float TransferMaxRate = 500f;

            // Stack transfer: ends when the hand is this far (m) from the slot.
            public const float TransferEndDistance = 0.15f;

            // A weapon taken out of the ring and let go: after this it's in the backpack, a holster or on the ground.
            public const float TakenWeaponCheckSeconds = 0.5f;

            // Meters the ring hangs below the eyes.
            public const float AroundPlayerBelowEyes = 0.25f;

            // Zoom limits and speed (ini favoritesRingZoom).
            public const float MinRingZoom = 0.5f;

            public const float MaxRingZoom = 2f;

            public const float RingZoomSpeed = 1f;

            public const float RingZoomPerWheelNotch = 0.05f;

            // The ini value (slider, 0...1) of a zoom factor and back.
            public static float ZoomToIni(float zoom) => Mathf.InverseLerp(MinRingZoom, MaxRingZoom, zoom);

            public static float IniToZoom(float iniValue) =>
                Mathf.Lerp(MinRingZoom, MaxRingZoom, Mathf.Clamp01(iniValue));

            // Stick deflection below this doesn't zoom.
            public const float ZoomStickDeadZone = 0.2f;

            // Carousel: how fast a spin slows down.
            public const float SpinDamping = 1.5f;

            // Carousel: slower spins (degrees/s) stop at once.
            public const float MinSpinVelocity = 5f;

            // Carousel: a drag faster than this (degrees/s) keeps spinning when let go.
            public const float StopSpinVelocity = 20f;

            // Carousel: a hand closer than this (m) to the ring's axis can't drag it.
            public const float MinDragAxisDistance = 0.1f;

            // Seconds a trigger press of the other hand may last to count as a click.
            public const float ClickSeconds = 0.6f;

            // Size (m) of a slot's rune/scroll.
            public const float SpellSize = 0.09f;

            // Weapons stand upright (blade up) and are longer than the runes.
            public const float WeaponSize = 0.16f;

            // The effect's radius in the slot, a share of the rune's size.
            public const float EffectFitShare = 0.7f;

            // The rune behind its effect / the effect while a hand is at it.
            public const float PreviewModelAlpha = 0.5f;

            public const float PreviewEffectHoverAlpha = 0.5f;

            // Size (m) of a favorite item in its slot.
            public const float ItemSize = 0.1f;

            // Seconds between looks for the colliders a real weapon/item in a slot has built (they ignore the body).
            public const float ColliderCheckSeconds = 0.5f;
        }
    }
}
