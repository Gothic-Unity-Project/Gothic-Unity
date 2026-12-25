using Gothic.Core.Const;
using Gothic.Core.Domain.Npc;
using Gothic.Core.Models.Animations;
using Gothic.Core.Models.Npc;
using Gothic.Core.Models.Vm;
using NUnit.Framework;
using ZenKit;
using WeaponState = Gothic.Core.Models.Vm.VmGothicEnums.WeaponState;
using WalkMode = Gothic.Core.Models.Vm.VmGothicEnums.WalkMode;

namespace Gothic.Tests.EditMode.Animations
{
    /// <summary>
    /// Gothic's draw/sheathe rules (WeaponDrawRules, HUMANS.MDS) and the event frame of a track
    /// (AnimationTrack.GetEventFrame): the standing draw and sheathe per weapon, the stance, the NPCs' one-step draws,
    /// slots and hands, what a draw command draws, when DEF_FIGHTMODE comes in forward and reversed tracks.
    /// </summary>
    public class WeaponDrawRulesTest
    {
        [Test]
        public void StandingDrawAndSheatheFollowHumansMds()
        {
            CollectionAssert.AreEqual(new[] { "t_Run_2_1H", "t_1H_2_1HRun" },
                WeaponDrawRules.GetStandingDrawAnimations(WeaponState.W1H));
            CollectionAssert.AreEqual(new[] { "t_2HRun_2_2H", "t_2H_2_Run" },
                WeaponDrawRules.GetStandingSheatheAnimations(WeaponState.W2H));
            CollectionAssert.AreEqual(new[] { "t_Run_2_BOW", "t_BOW_2_BOWRun" },
                WeaponDrawRules.GetStandingDrawAnimations(WeaponState.Bow));
            CollectionAssert.AreEqual(new[] { "t_Run_2_MAG", "t_MAG_2_MAGRun" },
                WeaponDrawRules.GetStandingDrawAnimations(WeaponState.Mage));
            CollectionAssert.IsEmpty(WeaponDrawRules.GetStandingDrawAnimations(WeaponState.NoWeapon));
        }

        [Test]
        public void StanceIsTheWeaponsRun()
        {
            Assert.AreEqual("s_CBOWRun", WeaponDrawRules.GetStance(WeaponState.CBow));
            Assert.AreEqual("s_FISTRun", WeaponDrawRules.GetStance(WeaponState.Fist));
            Assert.AreEqual("s_Run", WeaponDrawRules.GetStance(WeaponState.NoWeapon));
        }

        [Test]
        public void WeaponMovesInTheDrawsSecondAndTheSheathesFirstStep()
        {
            Assert.AreEqual(1, WeaponDrawRules.GetWeaponMoveStep(isDrawing: true));
            Assert.AreEqual(0, WeaponDrawRules.GetWeaponMoveStep(isDrawing: false));
        }

        [Test]
        public void NpcDrawsInOneStepRunningOrWalking()
        {
            Assert.AreEqual("t_1H_2_1HRun", WeaponDrawRules.GetDrawAnimation(WeaponState.W1H, WalkMode.Run));
            Assert.AreEqual("t_Move_2_2HMove", WeaponDrawRules.GetDrawAnimation(WeaponState.W2H, WalkMode.Walk));
            Assert.AreEqual("t_1HRun_2_1H", WeaponDrawRules.GetSheatheAnimation(WeaponState.W1H, WalkMode.Run));
            Assert.AreEqual("t_BOWMove_2_Move", WeaponDrawRules.GetSheatheAnimation(WeaponState.Bow, WalkMode.Walk));
        }

        [Test]
        public void SlotsAndHands()
        {
            Assert.AreEqual(Constants.SlotSword, WeaponDrawRules.GetStowSlotName(WeaponState.W1H));
            Assert.AreEqual(Constants.SlotLongsword, WeaponDrawRules.GetStowSlotName(WeaponState.W2H));
            Assert.AreEqual(Constants.SlotCrossbow, WeaponDrawRules.GetStowSlotName(WeaponState.CBow));
            Assert.AreEqual(Constants.SlotRightHand, WeaponDrawRules.GetHandSlotName(WeaponState.W2H));
            Assert.AreEqual(Constants.SlotLeftHand, WeaponDrawRules.GetHandSlotName(WeaponState.Bow));
            Assert.AreEqual(Constants.SlotLeftHand, WeaponDrawRules.GetHandSlotName(WeaponState.CBow));
            Assert.IsTrue(WeaponDrawRules.IsWeapon(WeaponState.CBow));
            Assert.IsFalse(WeaponDrawRules.IsWeapon(WeaponState.Fist));
            Assert.IsFalse(WeaponDrawRules.IsWeapon(WeaponState.Mage));
        }

        [Test]
        public void DrawCommandsChooseTheirWeapon()
        {
            Assert.AreEqual(WeaponState.W2H,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Any, WeaponState.W2H, WeaponState.Bow));
            Assert.AreEqual(WeaponState.Bow,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Any, WeaponState.NoWeapon, WeaponState.Bow));
            Assert.AreEqual(WeaponState.Fist,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Any, WeaponState.NoWeapon,
                    WeaponState.NoWeapon));
            Assert.AreEqual(WeaponState.Fist,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Melee, WeaponState.NoWeapon, WeaponState.CBow));
            Assert.AreEqual(WeaponState.CBow,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Ranged, WeaponState.W1H, WeaponState.CBow));
            Assert.AreEqual(WeaponState.NoWeapon,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Ranged, WeaponState.W1H, WeaponState.NoWeapon));
            Assert.AreEqual(WeaponState.Mage,
                WeaponDrawRules.ChooseDrawnState(WeaponDrawRequest.Magic, WeaponState.W1H, WeaponState.NoWeapon));
        }

        [Test]
        public void ForwardEventFrameCountsFromTheFirstFrame()
        {
            // t_Move_2_1hMove: frames 1..24, DEF_FIGHTMODE at 6.
            var track = CreateTrack(firstFrame: 1, frameCount: 24, AnimationDirection.Forward);

            Assert.AreEqual(5f, track.GetEventFrame(6));
            Assert.AreEqual(5f * track.FrameTime, track.GetEventTime(6), 0.0001f);
        }

        [Test]
        public void ReversedEventFrameComesAtTheEnd()
        {
            // t_1hRun_2_1h: frames 4..15 backwards, DEF_FIGHTMODE at 4 - the sword is in the sheath at the end.
            var track = CreateTrack(firstFrame: 4, frameCount: 12, AnimationDirection.Backward);

            Assert.AreEqual(11f, track.GetEventFrame(4));
        }

        [Test]
        public void EventFrameOutsideTheTrackIsClamped()
        {
            var track = CreateTrack(firstFrame: 4, frameCount: 12, AnimationDirection.Forward);

            Assert.AreEqual(0f, track.GetEventFrame(1));
            Assert.AreEqual(11f, track.GetEventFrame(40));
        }

        [Test]
        public void ThinnedKeyFramesScaleTheEventFrame()
        {
            // G1 potions: key frames at 10 fps, event numbers at 25.
            var track = CreateTrack(firstFrame: 0, frameCount: 10, AnimationDirection.Forward, fps: 10f);

            Assert.AreEqual(4f, track.GetEventFrame(10));
        }

        private static AnimationTrack CreateTrack(int firstFrame, int frameCount, AnimationDirection direction,
            float fps = 25f)
        {
            return new AnimationTrack
            {
                FirstFrame = firstFrame,
                FrameCount = frameCount,
                Fps = fps,
                FpsSource = 25f,
                FrameTime = 1f / fps,
                Direction = direction
            };
        }
    }
}
