using System;
using Gothic.Core.Adapters.Animations;
using Gothic.Core.Adapters.Animations.Morph;
using Gothic.Core.Animations;
using Gothic.Core.Models.Container;
using Gothic.Core.Extensions;
using UnityEngine;
using ZenKit.Daedalus;

namespace Gothic.Core.Adapters.Npc
{
    public class NpcPrefabProperties : MonoBehaviour
    {
        // Hero has different behaviour. e.g. no AIHandler attached and we therefore set the data from above (CacheHero())
        [SerializeField]
        private bool _isHero;

        // Values set via Inspector
        public AudioSource NpcSound;
        [Tooltip("Plays the *eventSFX clips of animations. Own source with the settings of NpcSound: "
                  + "their volume and range mustn't turn down its one-shots.")]
        public AudioSource AnimationSfxSound;
        public Transform Bip01;
        public Transform ColliderRootMotion;
        public AiHandler AiHandler;
        public Animation Animation;
        public AnimationSystem AnimationSystem;
        public NpcHeadAnimationHandler AnimationHeadHandler;
        public INpcSubtitles NpcSubtitles;

        [NonSerialized]
        public Transform Head;
        [NonSerialized]
        public HeadMorph HeadMorph;

        [NonSerialized]
        public VobContainer CurrentInteractable; // e.g. PSI_CAULDRON
        [NonSerialized]
        public GameObject CurrentInteractableSlot; // e.g. ZS_0


        private NpcContainer _npcContainer;

        private void Awake()
        {
            if (_isHero)
            {
                return;
            }

            // else
            var npcContainer = GetComponentInParent<NpcLoader>().Npc.GetUserData();
            npcContainer.PrefabProps = this;
            _npcContainer = npcContainer;
        }

        /// <summary>
        /// Read when shown (hover): the scripts rename an NPC once the hero learns who he is (C_NPC.name = "...",
        /// e.g. the vagrant who introduces himself as Terry in The Chronicles Of Myrtana, a Gothic 2 mod).
        /// </summary>
        public string GetFocusName()
        {
            return _npcContainer?.Instance?.GetName(NpcNameSlot.Slot0);
        }

        public bool IsHero()
        {
            return _isHero;
        }
    }
}
