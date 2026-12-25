using System;
using System.Collections;
using Gothic.Core.Domain.Vm;
using Gothic.Core.Extensions;
using Gothic.Core.Logging;
using Gothic.Core.Manager;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.UI;
using Gothic.Core.Models.Vm;
using Gothic.Core.Services;
using Gothic.Core.Services.Vobs;
using Reflex.Attributes;
using UnityEngine;
using ZenKit;
using Logger = Gothic.Core.Logging.Logger;

namespace Gothic.Core.Domain.Npc
{
    /// <summary>
    /// The end of The Chronicles Of Myrtana's intro: the hero jumps off the ship. In the original it is a cutscene, here
    /// the player gets his view back at the railing and jumps himself. The script's next step (fade to black, beach)
    /// follows when he is in the water - or after a while, if he doesn't find the way.
    /// </summary>
    public class HeroShipJumpDomain
    {
        [Inject] private readonly CutsceneCameraService _cutsceneCameraService;
        [Inject] private readonly UnityMonoService _unityMonoService;
        [Inject] private readonly GameStateService _gameStateService;

        private const string _jumpFunction = "Q101_SHIP_JUMP";
        private const float _maxSeconds = 20f;
        private const string _hintPolish = "Skacz do wody!";
        private const string _hintEnglish = "Jump into the water!";
        private const int _centralEurope = 1250;

        public bool IsWaiting { get; private set; }

        public static bool IsJump(DaedalusVm vm, string call)
        {
            return LeGoScriptCall.GetFunction(vm, call)?.Name.EqualsIgnoreCase(_jumpFunction) == true;
        }

        public void WaitForJump(NpcContainer hero, Action goOn)
        {
            if (IsWaiting)
                return;

            IsWaiting = true;
            _unityMonoService.StartCoroutine(Wait(hero, goOn));
        }

        private IEnumerator Wait(NpcContainer hero, Action goOn)
        {
            var vm = _gameStateService.GothicVm;
            var endTime = Time.time + _maxSeconds;
            // The script is done with this step first: it starts the camera that would show the jump.
            yield return null;
            _cutsceneCameraService.EndCurrent();
            GlobalEventDispatcher.PrintScreen.Invoke(new PrintScreenMessage(
                _gameStateService.Encoding.CodePage == _centralEurope ? _hintPolish : _hintEnglish,
                PrintScreenMessage.Centered, PrintScreenMessage.Centered, "FONT_OLD_20_WHITE.TGA", _maxSeconds / 2f));
            Logger.Log("[ShipJump] The player jumps himself.", LogCat.Misc);

            while (Time.time < endTime && vm == _gameStateService.GothicVm &&
                   hero.Props.BodyState is not (VmGothicEnums.BodyState.BsSwim or VmGothicEnums.BodyState.BsDive))
                yield return null;

            IsWaiting = false;
            // Another game was loaded meanwhile.
            if (vm != _gameStateService.GothicVm || !_gameStateService.IsHeroAlive)
                yield break;
            Logger.Log($"[ShipJump] Goes on, hero: {hero.Props.BodyState}.", LogCat.Misc);
            goOn();
        }
    }
}
