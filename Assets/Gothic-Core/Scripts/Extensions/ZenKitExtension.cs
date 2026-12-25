using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Gothic.Core.Const;
using Gothic.Core.Logging;
using Gothic.Core.Models.Container;
using Gothic.Core.Models.Vm;
using JetBrains.Annotations;
using MyBox;
using UnityEngine;
using ZenKit;
using ZenKit.Daedalus;
using ZenKit.Util;
using ZenKit.Vobs;
using Logger = Gothic.Core.Logging.Logger;
using TextureFormat = UnityEngine.TextureFormat;

namespace Gothic.Core.Extensions
{
    public static class ZenKitExtension
    {
        // Visuals of animated containers (.MDS) whose model has no hinged lid node.
        private static readonly string[] _containersWithoutLidNode =
        {
            "BARRELCONTAINER_", "WOODCHEST_", "GRAVEBIG_"
        };


        /// <summary>
        /// The item's instance symbol (e.g. ITMW_1H_SWORD) - a world item's vob name isn't always its symbol (mods, items
        /// placed in the world file). Inventory calls (CreateInvItems, Npc_RemoveInvItems) need the symbol.
        /// </summary>
        public static string GetSymbolName(this IItem item)
        {
            return !string.IsNullOrEmpty(item?.Instance) ? item.Instance : item?.Name;
        }

        /// <summary>
        /// The engine's scheme name of a mob's visual: "CHESTBIG_OCCHESTLARGE.MDS" -> "CHESTBIG", "CHAIR.ASC" -> "CHAIR".
        /// </summary>
        public static string GetVisualScheme([CanBeNull] this IVirtualObject vob)
        {
            var visual = vob?.Visual?.Name;
            if (string.IsNullOrEmpty(visual))
                return string.Empty;

            var scheme = System.IO.Path.GetFileNameWithoutExtension(visual);
            var underscore = scheme.IndexOf('_');
            return (underscore > 0 ? scheme.Substring(0, underscore) : scheme).ToUpperInvariant();
        }

        /// <summary>
        /// The NPC is the hero (GlobalHero) - never by Id == 0: a script can set it for any NPC.
        /// </summary>
        public static bool IsHero([CanBeNull] this NpcInstance npc, DaedalusVm vm)
        {
            return npc != null && vm?.GlobalHero is NpcInstance hero && hero.Index == npc.Index;
        }

        /// <summary>
        /// The instance script set an id (NPCs like GRD_282_Nek). Monsters don't: they keep the engine's default, their
        /// instance number (NpcInitializerDomain). The hero's script sets 0.
        /// </summary>
        public static bool HasScriptId(this NpcInstance npc)
        {
            return npc.Id != 0 && npc.Id != npc.Index;
        }

        /// <summary>
        /// The hero's container (GlobalHero). Null in menus / during boot, before the hero exists.
        /// </summary>
        [CanBeNull]
        public static NpcContainer GetHeroContainer([CanBeNull] this DaedalusVm vm)
        {
            return (vm?.GlobalHero as NpcInstance)?.GetUserData();
        }

        /// <summary>
        /// Pixels of one mip level: RGBA, or the data as stored by Gothic (e.g. compressed).
        /// A native ZenKit texture decodes just this level. ZenKit's CachedTexture.GetMipmapRgba() returns the raw
        /// data instead, so cached textures are read from their lists.
        /// </summary>
        public static byte[] GetMipmapPixels(this ITexture zkTexture, int level, bool rgba)
        {
            if (zkTexture.IsCached())
            {
                return rgba ? zkTexture.AllMipmapsRgba[level] : zkTexture.AllMipmapsRaw[level];
            }

            return rgba ? zkTexture.GetMipmapRgba(level) : zkTexture.GetMipmapRaw(level);
        }

        /// <summary>
        /// RGBA bytes of one mip level of an R5G6B5 texture. Uses ZenKit's RGBA data if it has it (a cached texture
        /// may only carry raw data) and decodes the raw data otherwise. Null if the level's data is too short.
        /// </summary>
        [CanBeNull]
        public static byte[] GetR5G6B5MipmapRgba(this ITexture zkTexture, int level)
        {
            var pixels = zkTexture.GetWidth(level) * zkTexture.GetHeight(level);
            var rgbaMips = zkTexture.IsCached() ? zkTexture.AllMipmapsRgba : null;
            var rgbaData = zkTexture.IsCached()
                ? rgbaMips != null && rgbaMips.Count > level ? rgbaMips[level] : null
                : zkTexture.GetMipmapRgba(level);
            if (rgbaData != null && rgbaData.Length == pixels * 4)
                return rgbaData;

            var raw = zkTexture.GetMipmapRaw(level);
            if (raw == null || raw.Length < pixels * 2)
                return null;

            var rgba = new byte[pixels * 4];
            for (var p = 0; p < pixels; p++)
            {
                var value = raw[p * 2] | (raw[p * 2 + 1] << 8);
                rgba[p * 4] = (byte)(((value >> 11) & 0x1F) * 255 / 31);
                rgba[p * 4 + 1] = (byte)(((value >> 5) & 0x3F) * 255 / 63);
                rgba[p * 4 + 2] = (byte)((value & 0x1F) * 255 / 31);
                rgba[p * 4 + 3] = 255;
            }
            return rgba;
        }

        /// <summary>
        /// An oCMobContainer without a lid to swing open: its visual isn't an .MDS (G1's orc mummies,
        /// CHESTBIG_ORCMUMMY.ASC) or its model has no "BIP01 CHEST_*_1" node, the one our chest prefab hinges (the
        /// barrels, wooden chests and graves of The Chronicles Of Myrtana, a Gothic 2 mod).
        /// It's used like other mobs and looted like a body.
        /// </summary>
        public static bool IsLidlessContainer([CanBeNull] this IVirtualObject vob)
        {
            if (vob is not IContainer)
                return false;

            var visualName = vob.Visual?.Name;
            if (string.IsNullOrEmpty(visualName))
                return false;

            return !vob.HasModelScriptVisual() || _containersWithoutLidNode.Any(i =>
                visualName.StartsWith(i, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The visual is a model script (.MDS) - the mob has animations of its own. Plain meshes (.MDL, .ASC) don't.
        /// </summary>
        public static bool HasModelScriptVisual([CanBeNull] this IVirtualObject vob)
        {
            var visualName = vob?.Visual?.Name;
            return !string.IsNullOrEmpty(visualName) &&
                   visualName.EndsWith(".MDS", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Beds are oCMobDoors in Gothic's data - recognizable only by their visual (G1 BED_*, G2 also BEDHIGH_*).
        /// </summary>
        public static bool IsBed([CanBeNull] this IVirtualObject vob)
        {
            var visualName = vob?.Visual?.Name;
            return !string.IsNullOrEmpty(visualName) &&
                   visualName.StartsWith("BED", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A real door (oCMobDoor), not one of the beds Gothic's data makes oCMobDoors too (IsBed).
        /// </summary>
        public static bool IsDoor([CanBeNull] this IVirtualObject vob)
        {
            return vob is IDoor && !vob.IsBed();
        }

        /// <summary>
        /// A door or a chest: in VR it swings on a physical hinge (VRMobHinge). The hero doesn't use it like other mobs
        /// (the mob grab, its own state animations); an NPC's AI_UseMob swings the hinge (MobAnimationService).
        /// </summary>
        public static bool IsHingeMob([CanBeNull] this IVirtualObject vob)
        {
            return vob.IsDoor() || vob is IContainer;
        }

        /// <summary>
        /// oCMobLockable's fields: doors and chests are both lockable, but ZenKit has no common interface for them.
        /// Returns false if the vob is neither.
        /// </summary>
        public static bool TryGetLock([CanBeNull] this IVirtualObject vob, out bool isLocked, out string key,
            out string pickString)
        {
            switch (vob)
            {
                case IDoor door:
                    isLocked = door.IsLocked;
                    key = door.Key;
                    pickString = door.PickString;
                    return true;
                case IContainer container:
                    isLocked = container.IsLocked;
                    key = container.Key;
                    pickString = container.PickString;
                    return true;
                default:
                    isLocked = false;
                    key = null;
                    pickString = null;
                    return false;
            }
        }

        /// <summary>
        /// Locks or unlocks a door or chest (oCMobLockable's locked flag). Returns false if the vob is neither.
        /// </summary>
        public static bool TrySetLocked([CanBeNull] this IVirtualObject vob, bool isLocked)
        {
            switch (vob)
            {
                case IDoor door:
                    door.IsLocked = isLocked;
                    return true;
                case IContainer container:
                    container.IsLocked = isLocked;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Like Gothic, a trigger counts its remaining activations down in CountCanBeActivated, which save games store
        /// (a .zen sets it to MaxActivationCount: -1 = unlimited, 0 = never, N = N times).
        /// Returns false if no activation is left.
        /// </summary>
        public static bool TryConsumeActivation(this ITrigger trigger)
        {
            if (trigger.MaxActivationCount < 0)
                return true;

            if (trigger.CountCanBeActivated <= 0)
                return false;

            trigger.CountCanBeActivated--;
            return true;
        }

        /// <summary>
        /// A triggered loop mover (windmill, mill wheel) keeps running - also in save games, like Gothic's moverState
        /// Opening. A world file stores no mover state (ZenKit's default is Open), so on a fresh world it only comes
        /// from a trigger.
        /// </summary>
        public static bool IsLoopRunning(this IMover mover)
        {
            return mover.Behavior == MoverBehavior.Loop &&
                   mover.MoverState == (int)VmGothicEnums.MoverState.Opening;
        }

        /// <summary>
        /// Stores a running loop in the mover's save fields: the segment from key on and the position inside it
        /// (progress 0...1). Also for a loop triggered before its GO exists (lazy loading) - MoverAdapter starts it.
        /// </summary>
        public static void SetLoopRunning(this IMover mover, int key, float progress)
        {
            var keyCount = Math.Max(1, mover.Keyframes.Count);
            mover.ActKeyframe = key;
            mover.NextKeyframe = (key + 1) % keyCount;
            mover.ActKeyframeF = key + progress;
            mover.AdvanceDir = 1;
            mover.MoverState = (int)VmGothicEnums.MoverState.Opening;
        }

        /// <summary>
        /// A visual name is either extracted from Visual.Name or Name of VOB itself.
        /// </summary>
        public static string GetVisualName([CanBeNull] this IVirtualObject vob)
        {
            if (vob == null)
            {
                return "";
            }

            if (vob.Visual != null && vob.Visual.Name.NotNullOrEmpty())
            {
                return vob.Visual.Name;
            }
            else
            {
                // Fallback
                return vob.Name;
            }
        }

        /// <summary>
        /// NPC_FLAG_IMMORTAL: takes no damage, Marvin's kill doesn't work (e.g. Diego in G1).
        /// </summary>
        public static bool IsImmortal(this NpcInstance npc)
        {
            return ((int)npc.Flags & FightConst.NpcFlagImmortal) != 0;
        }

        /// <summary>
        /// Convenient shortcut to retrieve and cast NpcData object from NpcInstance property.
        /// </summary>
        [CanBeNull]
        public static NpcContainer GetUserData(this NpcInstance instance)
        {
            return instance?.UserData as NpcContainer;
        }

        /// <summary>
        /// The GIL_VALUES slot holding the values (turn speed, jump heights, ...) of the NPC's guild. The scripts fill
        /// only GIL_HUMAN for all human guilds ("set constants for ALL human guilds", Constants.d), monsters have their
        /// own slot. The hero is human: its values are in GIL_HUMAN.
        /// </summary>
        public static int GetValuesGuild(this NpcInstance npc)
        {
            return npc.Guild <= (int)VmGothicEnums.Guild.GIL_SEPERATOR_HUM
                ? (int)VmGothicEnums.Guild.GIL_HUMAN
                : npc.Guild;
        }

        public static TextureFormat AsUnityTextureFormat(this ZenKit.TextureFormat format)
        {
            return format switch
            {
                ZenKit.TextureFormat.Dxt1 => TextureFormat.DXT1,
                ZenKit.TextureFormat.Dxt5 => TextureFormat.DXT5,
                ZenKit.TextureFormat.R5G6B5 => TextureFormat.RGB565,
                _ => TextureFormat.RGBA32 // Everything else we need to use uncompressed for Unity (e.g. DXT3).
            };
        }

        /// <summary>
        /// According to this blog post, we can transform 3x3 into 4x4 matrix:
        /// @see https://forum.unity.com/threads/convert-3x3-rotation-matrix-to-euler-angles.1086392/#post-7002275
        /// Hint: m33 needs to be 1 to work properly
        /// </summary>
        public static Quaternion ToUnityQuaternion(this Matrix3x3 matrix)
        {
            var unityMatrix = new Matrix4x4
            {
                m00 = matrix.M11,
                m01 = matrix.M12,
                m02 = matrix.M13,

                m10 = matrix.M21,
                m11 = matrix.M22,
                m12 = matrix.M23,

                m20 = matrix.M31,
                m21 = matrix.M32,
                m22 = matrix.M33,

                m33 = 1
            };

            return unityMatrix.rotation;
        }

        public static Matrix4x4 ToUnityMatrix(this System.Numerics.Matrix4x4 matrix)
        {
            return new Matrix4x4
            {
                m00 = matrix.M11,
                m01 = matrix.M12,
                m02 = matrix.M13,
                m03 = matrix.M14,

                m10 = matrix.M21,
                m11 = matrix.M22,
                m12 = matrix.M23,
                m13 = matrix.M24,

                m20 = matrix.M31,
                m21 = matrix.M32,
                m22 = matrix.M33,
                m23 = matrix.M34,

                m30 = matrix.M41,
                m31 = matrix.M42,
                m32 = matrix.M43,
                m33 = matrix.M44
            };
        }

        public static BoneWeight ToBoneWeight(this List<SoftSkinWeightEntry> weights, List<int> nodeMapping)
        {
            if (weights == null)
            {
                throw new ArgumentNullException("Weights are null.");
            }

            if (weights.Count == 0 || weights.Count > 4)
            {
                throw new ArgumentOutOfRangeException(
                    $"Only 1...4 weights are currently supported but >{weights.Count}< provided.");
            }

            var data = new BoneWeight();

            for (var i = 0; i < weights.Count; i++)
            {
                var index = Array.IndexOf(nodeMapping.ToArray(), weights[i].NodeIndex);
                if (index == -1)
                {
                    throw new ArgumentException(
                        $"No matching node index found in nodeMapping for weights[{i}].nodeIndex.");
                }

                switch (i)
                {
                    case 0:
                        data.boneIndex0 = index;
                        data.weight0 = weights[i].Weight;
                        break;
                    case 1:
                        data.boneIndex1 = index;
                        data.weight1 = weights[i].Weight;
                        break;
                    case 2:
                        data.boneIndex2 = index;
                        data.weight2 = weights[i].Weight;
                        break;
                    case 3:
                        data.boneIndex3 = index;
                        data.weight3 = weights[i].Weight;
                        break;
                }
            }

            return data;
        }

        [CanBeNull]
        public static string GetSymbolString(this DaedalusVm vm, string symbolName, ushort index = 0)
        {
            var symbol = vm.GetSymbolByName(symbolName);
            if (symbol == null)
                return string.Empty;
            
            return symbol.GetString(index);
        }
        
        [CanBeNull]
        public static int GetSymbolInt(this DaedalusVm vm, string symbolName, ushort index = 0)
        {
            var symbol = vm.GetSymbolByName(symbolName);

            if (symbol == null)
                return -1;
            
            return symbol.GetInt(index);
        }
        
        /// <summary>
        /// The C_SVM member a script's SVM key ($MONSTERKILLED, "$Aargh_1") names, i.e. the line's audio/subtitle name.
        /// The switch holds the keys whose names differ from ZenKit's property (G1's truncated keys, ZenKit typos),
        /// every other key is found by name among all members ZenKit knows (G1 and G2, cached once). Switch first,
        /// as it's faster than reflection: https://www.jacksondunstan.com/articles/2972
        /// </summary>
        [SuppressMessage("ReSharper", "StringLiteralTypo")]
        public static string GetAudioName(this SvmInstance svm, string svmEntry)
        {
            var fileName = svmEntry.ToLower() switch
            {
                "$stopmagic" => svm.StopMagic,
                "$isaidstopmagic" => svm.ISaidStopMagic,
                "$weapondown" => svm.WeaponDown,
                "$isaidweapondown" => svm.ISaidWeaponDown,
                "$watchyouraim" => svm.WatchYourAim,
                "$watchyouraimangry" => svm.WatchYourAimAngry,
                "$whatareyoudoing" => svm.WhatAreYouDoing,
                "$letsforgetourlittlefight" => svm.LetsForgetOurLittleFight,
                "$strange" => svm.Strange,
                "$diemonster" => svm.DieMonster,
                "$diemortalenemy" => svm.DieMortalEnemy,
                "$nowwait" => svm.NowWait,
                "$youstillnothaveenough" => svm.YouStillNotHaveEnough,
                "$youaskedforit" => svm.YouAskedForIt,
                "$nowwaitintruder" => svm.NowWaitIntruder,
                "$iwillteachyourespectforforei" => svm.IWillTeachYouRespectForForeignProperty,
                "$dirtythief" => svm.DirtyThief,
                "$youattackedmycharge" => svm.YouAttackedMyCharge,
                "$youkilledoneofus" => svm.YouKilledOneOfUs,
                "$dead" => svm.Dead,
                "$aargh_1" => svm.Aargh1,
                "$aargh_2" => svm.Aargh2,
                "$aargh_3" => svm.Aargh3,
                "$berzerk" => svm.Berzerk,
                "$youllbesorryforthis" => svm.YoullBeSorryForThis,
                "$yesyes" => svm.YesYes,
                "$shitwhatamonster" => svm.ShitWhatAMonster,
                "$help" => svm.Help,
                "$wewillmeetagain" => svm.WeWillMeetAgain,
                "$nevertrythatagain" => svm.NeverTryThatAgain,
                "$itakeyourweapon" => svm.ITakeYourWeapon,
                "$itookyourore" => svm.ITookYourOre,
                "$shitnoore" => svm.ShitNoOre,
                "$handsoff" => svm.HandsOff,
                "$getoutofhere" => svm.GetOutOfHere,
                "$youviolatedforbiddenterritor" => svm.YouViolatedForbiddenTerritory,
                // ZenKit's typos.
                "$doesntwork" => svm.DoesntMork,
                "$youwannafoolme" => svm.YouWannaFoolMe,
                "$whatsthissupposedtobe" => svm.WhatsThisSupposedToBe,
                "$whyareyouinhere" => svm.WhyAreYouInHere,
                "$whatdidyouinthere" => svm.WhatDidYouInThere,
                "$wisemove" => svm.WiseMove,
                "$alarm" => svm.Alarm,
                "$intruderalert" => svm.IntruderAlert,
                "$behindyou" => svm.BehindYou,
                "$theresafight" => svm.TheresAFight,
                "$heyheyhey" => svm.HeyHeyHey,
                "$cheerfight" => svm.CheerFight,
                "$cheerfriend" => svm.CheerFriend,
                "$ooh" => svm.Ooh,
                "$yeahwelldone" => svm.YeahWellDone,
                "$runcoward" => svm.RunCoward,
                "$hedefeatedhim" => svm.HeDefeatedhim,
                "$hedeservedit" => svm.HeDeservEdit,
                "$hekilledhim" => svm.HeKilledHim,
                "$itwasagoodfight" => svm.ItWasAGoodFight,
                "$awake" => svm.Awake,
                "$friendlygreetings" => svm.FriendlyGreetings,
                "$algreetings" => svm.AlGreetings,
                "$magegreetings" => svm.MageGreetings,
                "$sectgreetings" => svm.SectGreetings,
                "$thereheis" => svm.ThereHeIs,
                "$nolearnnopoints" => svm.NoLearnNoPoints,
                "$nolearnovermax" => svm.NoLearnOverMax,
                "$nolearnyoualreadyknow" => svm.NoLearnYouAlreadyKnow,
                "$nolearnyourebetter" => svm.NoLearnYoureBetter,
                "$heyyou" => svm.HeyYou,
                "$notnow" => svm.NotNow,
                "$whatdoyouwant" => svm.WhatDoYouWant,
                "$isaidwhatdoyouwant" => svm.ISaidWhatDoYouWant,
                "$makeway" => svm.MakeWay,
                "$outofmyway" => svm.OutOfMyWay,
                "$youdeaforwhat" => svm.YouDeafOrWhat,
                "$lookingfortroubleagain" => svm.LookingForTroubleAgain,
                "$lookaway" => svm.LookAway,
                "$okaykeepit" => svm.OkayKeepIt,
                "$whatsthat" => svm.WhatsThat,
                "$thatsmyweapon" => svm.ThatsMyWeapon,
                "$giveittome" => svm.GiveItTome,
                "$youcankeepthecrap" => svm.YouCanKeepTheCrap,
                "$theykilledmyfriend" => svm.TheyKilledMyFriend,
                "$youdisturbedmyslumber" => svm.YouDisturbedMySlumber,
                "$suckergotsome" => svm.SuckerGotSome,
                "$suckerdefeatedebr" => svm.SuckerDefeatedEbr,
                "$suckerdefeatedgur" => svm.SuckerDefeatedGur,
                "$suckerdefeatedmage" => svm.SuckerDefeatedMage,
                "$suckerdefeatednov_guard" => svm.SuckerDefeatedNovGuard,
                "$suckerdefeatedvlk_guard" => svm.SuckerDefeatedVlkGuard,
                "$youdefeatedmycomrade" => svm.YouDefeatedMyComrade,
                "$youdefeatednov_guard" => svm.YouDefeatedNovGuard,
                "$youdefeatedvlk_guard" => svm.YouDefeatedVlkGuard,
                "$youstolefromme" => svm.YouStoleFromMe,
                "$youstolefromus" => svm.YouStoleFromUs,
                "$youstolefromebr" => svm.YouStoleFromEbr,
                "$youstolefromgur" => svm.YouStoleFromGur,
                "$stolefrommage" => svm.StoleFromMage,
                "$youkilledmyfriend" => svm.YouKilledmyfriend,
                "$youkilledebr" => svm.YouKilledEbr,
                "$youkilledgur" => svm.YouKilledGur,
                "$youkilledmage" => svm.YouKilledMage,
                "$youkilledocfolk" => svm.YouKilledOcFolk,
                "$youkilledncfolk" => svm.YouKilledNcFolk,
                "$youkilledpsifolk" => svm.YouKilledPsiFolk,
                "$getthingsright" => svm.GetThingsRight,
                "$youdefeatedmewell" => svm.YouDefeatedMeWell,
                "$smalltalk01" => svm.Smalltalk01,
                "$smalltalk02" => svm.Smalltalk02,
                "$smalltalk03" => svm.Smalltalk03,
                "$smalltalk04" => svm.Smalltalk04,
                "$smalltalk05" => svm.Smalltalk05,
                "$smalltalk06" => svm.Smalltalk06,
                "$smalltalk07" => svm.Smalltalk07,
                "$smalltalk08" => svm.Smalltalk08,
                "$smalltalk09" => svm.Smalltalk09,
                "$smalltalk10" => svm.Smalltalk10,
                "$smalltalk11" => svm.Smalltalk11,
                "$smalltalk12" => svm.Smalltalk12,
                "$smalltalk13" => svm.Smalltalk13,
                "$smalltalk14" => svm.Smalltalk14,
                "$smalltalk15" => svm.Smalltalk15,
                "$smalltalk16" => svm.Smalltalk16,
                "$smalltalk17" => svm.Smalltalk17,
                "$smalltalk18" => svm.Smalltalk18,
                "$smalltalk19" => svm.Smalltalk19,
                "$smalltalk20" => svm.Smalltalk20,
                "$smalltalk21" => svm.Smalltalk21,
                "$smalltalk22" => svm.Smalltalk22,
                "$smalltalk23" => svm.Smalltalk23,
                "$smalltalk24" => svm.Smalltalk24,
                "$om" => svm.Om,
                "$sc_heywaitasecond" => svm.ScHeyWaitASecond,
                "$sc_heyturnaround" => svm.ScHeyTurnAround,
                "$sc_heyturnaround02" => svm.ScHeyTurnAround02,
                "$sc_heyturnaround03" => svm.ScHeyTurnAround03,
                "$sc_heyturnaround04" => svm.ScHeyTurnAround04,
                _ => GetSvmMemberByName(svm, svmEntry)
            };

            // A key ZenKit doesn't know (a mod's own C_SVM member): OutputSvm falls back to SVM_<voice>_<key>.
            if (fileName == null)
                Logger.LogWarningOnce(svmEntry, $"[Svm] Key {svmEntry} is no C_SVM member ZenKit knows.", LogCat.Dialog);

            return fileName;
        }

        // Every string member of ZenKit's SvmInstance by its name without '_', lower case (SMALLTALK28 -> smalltalk28).
        private static Dictionary<string, PropertyInfo> _svmMembers;

        [CanBeNull]
        private static string GetSvmMemberByName(SvmInstance svm, string svmEntry)
        {
            if (_svmMembers == null)
            {
                _svmMembers = new Dictionary<string, PropertyInfo>();
                foreach (var property in typeof(SvmInstance).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (property.PropertyType == typeof(string) && property.GetIndexParameters().Length == 0)
                        _svmMembers[NormalizeSvmName(property.Name)] = property;
                }
            }

            if (!_svmMembers.TryGetValue(NormalizeSvmName(svmEntry), out var member))
                return null;

            // A member the game's C_SVM doesn't have (a G2 key in G1) is empty.
            var value = member.GetValue(svm) as string;
            return string.IsNullOrEmpty(value) ? null : value;
        }

        private static string NormalizeSvmName(string name)
        {
            return name.TrimStart('$').Replace("_", string.Empty).ToLowerInvariant();
        }

        /// <summary>
        /// Movers, triggers and chests are looked up by name (Wld_SendTrigger, chained targets, Mob_HasItems) - root
        /// and child VOBs alike. The one rule for GameStateService.RegisterNamedVob and the child VOB loader.
        /// </summary>
        public static bool IsLookedUpByName(this VirtualObjectType type)
        {
            return type is VirtualObjectType.zCMover or VirtualObjectType.oCTriggerScript
                or VirtualObjectType.zCTriggerList or VirtualObjectType.zCCodeMaster
                or VirtualObjectType.zCTrigger or VirtualObjectType.zCMoverController
                or VirtualObjectType.zCMessageFilter or VirtualObjectType.oCMobContainer;
        }

        /// <summary>
        /// Like the engine: polygons of materials with noCollDet don't collide (bushes, leaves). Water is not
        /// handled here - the callers decide that.
        /// </summary>
        public static bool IsCollidable(this IMaterial material)
        {
            return !material.DisableCollision;
        }
    }
}
