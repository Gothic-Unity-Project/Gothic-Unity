using System.Collections.Generic;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Dialog;
using ZenKit;
using ZenKit.Daedalus;

namespace Gothic.Core.Models.Npc
{
    public class DialogModel
    {
        public List<InfoInstance> Instances = new();
        public bool IsInDialog;
        public NpcContainer CurrentDialogNpc;

        /// <summary>
        /// The NPC whose queue carries the hero's lines right now (the one he spoke to last in this dialog - in a
        /// trialog not always CurrentDialogNpc). Nobody runs the VR hero's own queue: his other script actions
        /// (AI_DrawWeapon, AI_PlayAni, ...) go into this queue too, to run in the script's order. Null before his
        /// first line.
        /// </summary>
        public NpcContainer HeroLineQueueNpc;

        /// <summary>
        /// Set from C# when the hero physically initiates dialog (collision/grab).
        /// False when the NPC initiates (e.g. important dialog walks to player).
        /// Used to suppress hero's reactive "hey" SVM lines for NPC-initiated conversations.
        /// </summary>
        public bool WasPlayerInitiated;

        public CutsceneLibrary CutsceneLibrary;

        public int GestureCount;

        public InfoInstance CurrentInstance;
        public List<DialogOption> CurrentOptions = new();

        /// <summary>
        /// The dialog box shows the choices - nobody talks.
        /// </summary>
        public bool IsChoosing;

        /// <summary>
        /// The END entry (DIALOG_ENDE) of the shown main choices. Null for sub-choices (Info_AddChoice) and choices
        /// without END - like in Gothic, those can't be left.
        /// </summary>
        public InfoInstance ExitInfo;

        /// <summary>
        /// The hero is in a dialog with this NPC.
        /// </summary>
        public bool IsTalkingTo(NpcContainer npc)
        {
            return IsInDialog && npc != null && CurrentDialogNpc == npc;
        }

        public void Dispose()
        {
            IsInDialog = false;
            WasPlayerInitiated = false;
            CurrentInstance = null;
            CurrentOptions.Clear();
            GestureCount = 0;
            CurrentDialogNpc = null;
            HeroLineQueueNpc = null;
            IsChoosing = false;
            ExitInfo = null;
        }
    }
}
