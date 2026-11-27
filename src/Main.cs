using BepInEx;
using mcevilslug;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using On.MoreSlugcats;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using MonoMod.RuntimeDetour;
using RWCustom;
using UnityEngine;

namespace SlugTemplate
{
    [BepInPlugin(MOD_ID, "Evil McEvilslug", "0.1.0")]
    
    [BepInDependency("dynamicpupspawns", BepInDependency.DependencyFlags.HardDependency)]

    class Main : BaseUnityPlugin
    {   
        public const string MOD_ID = "mcevilslug";

        private const int QUARTER_FOOD_AMOUNT_MUSHROOM = 2;
        private const int FOOD_AMOUNT_KARMAFLOWER = 1;

        private const int ROUGH_GRAB_AND_MAUL_COUNTER = 20;
        private const int SLUG_TO_BACK_COUNTER = 10;

        private const int PUP_CHUNK_GRAB = 0;

        private const float _SNIFF_HOLD_SECONDS = 0.2f;
        private float _sniffHeldSeconds = 0f;
        private bool _sniffing = false;
        private const float _SNIFF_DURATION = 1.5f;
        private float _sniffedFor = 0f;

        Dictionary<int, float> _pupRoomTimes = new();
        private float _worldTime = 0f;
        private int _maxVoidSpawn = 15;
        private int _minVoidSpawn = 1;
        private float _maxAge = 400f;
        private float _extraJumpHeightMult = 1.25f;

        public ConditionalWeakTable<Player, EvilSlugcatData> evilPupData = new ();

        internal static BindingFlags bfAll = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        public void OnEnable()
        {
            On.RainWorld.OnModsInit += Extras.WrapInit(LoadResources);

            //register and unregister enums
            //On.RainWorld.OnModsEnabled += RainWorld_OnModsEnabled;
            EvilEnums.RegisterValues();
            On.RainWorld.OnModsDisabled += RainWorld_OnModsDisabled;

            //world hooks
            On.World.SpawnPupNPCs += ClearPupTrackingValues;
            On.RainWorldGame.Update += IncrementWorldTime;
            //On.Player.SpitOutOfShortCut += CheckIfPupPassedThroughRoom;

            //player hooks
            On.Player.ObjectEaten += AddFood;
            //On.Player.Grabbed += EvilDangerGrasp;
            On.Player.GrabUpdate += EvilGrabUpdate;
            // On.Player.CanIPutDeadSlugOnBack += DeadSlugEatOrOnBack;
            On.Player.ThrownSpear += EvilSpearThrow;
            On.Player.Update += EvilPlayerUpdates;
            //On.Player.Jump += LogSoundErrors;
            On.Player.Jump += EvilJump;
            // On.Player.UpdateBodyMode += TryClimbing;
            
            //THIS BREAKS CARRYING & ROUGH GRABBING
            //On.Player.IsCreatureImmuneToPlayerGrabStun += RoughGrabDoesntStun;
            
            //slugnpc hooks
            SlugNPCAI.Move += PupMove;
            SlugNPCAI.Update += PupUpdate;
            SlugNPCAI.DecideBehavior += PupBehavior;

            try
            {
                IL.Player.Update += NoPopcorn;
                
                new Hook(
                    typeof(SaveState).GetProperty(nameof(SaveState.CanSeeVoidSpawn))!.GetGetMethod(), 
                    typeof(Main).GetMethod(nameof(CanSeeVoidSpawnHook)));
                // new Hook(typeof(Player).GetProperty(nameof(Player.CanPutSlugToBack))!.GetGetMethod(),
                //     typeof(Main).GetMethod(nameof(EvilPutSlugToBack)));
            }
            catch (Exception e)
            {
                Logger.LogError(e);
            }
        }
        

        public static bool CanSeeVoidSpawnHook(Func<SaveState, bool> orig, SaveState self)
        {
            if (self.progression.PlayingAsSlugcat.value == MOD_ID)
            {
                return true;
            }
            return orig(self);
        }

        private void CheckIfPupPassedThroughRoom(On.Player.orig_SpitOutOfShortCut orig, Player self, IntVector2 pos, Room newRoom, bool spitOutAllSticks)
        {
            try
            {
                if (newRoom.abstractRoom.realizedRoom != null
                    && !self.isNPC
                    && _pupRoomTimes.TryGetValue(newRoom.abstractRoom.index, out var _))
                {
                    newRoom.PlaySound(SoundID.Token_Collect);
                    Debug.Log("[Evilslug] A pup passed through this room");
                }
            }
            catch (Exception e)
            {
                Logger.LogError("An exception was caught and logged in CheckIfPupPassedThroughRoom");
                Debug.LogException(e);
            }
            
            orig(self, pos, newRoom, spitOutAllSticks);
        }

        private void IncrementWorldTime(On.RainWorldGame.orig_Update orig, RainWorldGame self)
        {
            orig(self);
            
            if (!self.paused)
            {
                _worldTime += Time.deltaTime;
            }
        }

        private int ClearPupTrackingValues(On.World.orig_SpawnPupNPCs orig, World self)
        {
            _pupRoomTimes.Clear();
            _worldTime = 0f;
            
            return orig(self);
        }
        
        private void LogSoundErrors(On.Player.orig_Jump orig, Player self)
        {
            orig(self);
            
            SoundLoader loader = self.room.world.game.rainWorld.processManager.soundLoader;
            string soundErrors = "Sound Loader Errors:";
            foreach (string s in loader.errors)
            {
                soundErrors += "\n" + s;
            }
            Logger.LogInfo(soundErrors);
        }

        private void LoadResources(RainWorld rainWorld)
        {
            Futile.atlasManager.LoadImage("atlases/puptracks/pup_track");
        }

        // private void RainWorld_OnModsEnabled(On.RainWorld.orig_OnModsEnabled orig,
        //     RainWorld self, ModManager.Mod[] newlyEnabledMods)
        // {
        //     orig(self, newlyEnabledMods);
        //     EvilEnums.RegisterValues();
        // }

        private void RainWorld_OnModsDisabled(On.RainWorld.orig_OnModsDisabled orig,
            RainWorld self, ModManager.Mod[] newlyDisabledMods)
        {
            orig(self, newlyDisabledMods);
            foreach (ModManager.Mod mod in newlyDisabledMods)
                if (mod.id == MOD_ID)
                    EvilEnums.UnregisterValues();
        }

        private void AddFood(On.Player.orig_ObjectEaten orig, Player self, IPlayerEdible edible)
        {
            if (self.slugcatStats.name.value == MOD_ID)
            {
                if (edible.GetType().Name == nameof(KarmaFlower))
                {
                    self.AddFood(FOOD_AMOUNT_KARMAFLOWER);
                }
                if (edible.GetType().Name == nameof(Mushroom))
                {
                    for (int i = QUARTER_FOOD_AMOUNT_MUSHROOM; i > 0; i--)
                    {
                        self.AddQuarterFood();
                    }
                }
            }

            orig(self, edible);
        }
        
        private void EvilDangerGrasp(On.Player.orig_Grabbed orig, Player self, Creature.Grasp grasp)
        {
            EvilSlugcatData pup = evilPupData.GetOrCreateValue(self);
            
            //attempted noisypup compatibility for debugging purposes
            if (grasp.grabber is Player evilslug && evilslug.slugcatStats.name.value == MOD_ID && pup.BeingRoughGrabbed)
            {
                self.dangerGraspTime = 0;
                self.dangerGrasp = grasp;
                return;
            }

            orig(self, grasp);
        }

        private void EvilGrabUpdate(On.Player.orig_GrabUpdate orig, Player self, bool eu)
        {
            EvilSlugcatData evilslug = evilPupData.GetOrCreateValue(self);
            EvilSlugcatData debugPupdata = null;
            Player pup = null;
            
            if (self.input[0].pckp && self.grasps[0] != null &&
            self.slugcatStats.name.value == MOD_ID
            && self.grasps[0].grabbed is Creature crit
            && !crit.dead
            && crit is Player slugcat)
            {
                // Logger.LogInfo(
                //     $"Before maul grab: grasp0={self.grasps[0]?.grabbed}, " +
                //     $"target={slugcat}, grabbedBy={slugcat.grabbedBy?.Count}");
                // Debug.Log($"Before maul grab: grasp0={self.grasps[0]?.grabbed}, " +
                //           $"target={slugcat}, grabbedBy={slugcat.grabbedBy?.Count}");
                
                evilslug.FramesPickupHeld += 1;
                EvilSlugcatData pupData = evilPupData.GetOrCreateValue(slugcat);
                debugPupdata = pupData;
                pup = slugcat;
                
                if (self.input[1].AnyDirectionalInput && !self.input[0].AnyDirectionalInput)
                {
                    evilslug.FramesSlugToBackInput = 0;
                }
                // if (self.input[0].AnyDirectionalInput)
                // {
                //     evilslug.FramesSlugToBackInput += 1;
                //     if (evilslug.FramesSlugToBackInput >= SLUG_TO_BACK_COUNTER)
                //     {
                //         Logger.LogInfo("Placing pup on back");
                //         pupData.BeingRoughGrabbed = false;
                //         
                //         self.slugOnBack.SlugToBack(slugcat);
                //         evilslug.FramesSlugToBackInput = 0;
                //         evilslug.FramesPickupHeld = 0;
                //     }
                // }
                else if (evilslug.FramesPickupHeld >= ROUGH_GRAB_AND_MAUL_COUNTER && !pupData.BeingRoughGrabbed)
                {
                    pupData.BeingRoughGrabbed = true;
                    //slugcat.standing = false;
                    // Logger.LogInfo(
                    //     $"Before vanilla GrabUpdate: " +
                    //     $"grasp0={self.grasps[0]?.grabbed}, " +
                    //     $"grasp1={self.grasps[1]?.grabbed}, " +
                    //     $"maulTimer={self.maulTimer}, " +
                    //     $"pckp={self.input[0].pckp}");
                    // Debug.Log(
                    //     $"Before vanilla GrabUpdate: " +
                    //     $"grasp0={self.grasps[0]?.grabbed}, " +
                    //     $"grasp1={self.grasps[1]?.grabbed}, " +
                    //     $"maulTimer={self.maulTimer}, " +
                    //     $"pckp={self.input[0].pckp}");
                    self.Grab(slugcat, 0, PUP_CHUNK_GRAB, Creature.Grasp.Shareability.CanNotShare, 0.5f, true, true);
                    // Logger.LogInfo(
                    //     $"After maul grab: grasp0={self.grasps[0]?.grabbed}, " +
                    //     $"targetGrabbedBy={slugcat.grabbedBy?.Count}");
                    // Debug.Log(
                    //     $"After maul grab: grasp0={self.grasps[0]?.grabbed}, " +
                    //     $"targetGrabbedBy={slugcat.grabbedBy?.Count}");
                    
                    evilslug.FramesPickupHeld = 0;
                }
                else if (pupData.BeingRoughGrabbed && evilslug.FramesPickupHeld >= ROUGH_GRAB_AND_MAUL_COUNTER)
                {
                    self.MaulingUpdate(0);
                    pupData.BeingRoughGrabbed = false;
                    evilslug.FramesPickupHeld = 0;
                }
            }
            else
            {
                evilslug.FramesPickupHeld = 0;
            }
            
            Logger.LogInfo(
                $"BEFORE vanilla: " +
                $"grasp0={(self.grasps[0]?.grabbed?.ToString() ?? "NULL")}, " +
                $"maulTimer={self.maulTimer}, " +
                $"pckp={self.input[0].pckp}");

            orig(self, eu);

            Logger.LogInfo(
                $"AFTER vanilla: " +
                $"grasp0={(self.grasps[0]?.grabbed?.ToString() ?? "NULL")}, " +
                $"maulTimer={self.maulTimer}, " +
                $"targetGrabbedBy={pup?.grabbedBy.Count}, " +
                $"BeingRoughGrabbed={debugPupdata?.BeingRoughGrabbed}");
        }
        
        // private static bool EvilPutSlugToBack(Func<Player, bool> orig, Player self)
        // {
        //     if (self.slugcatStats.name.value == MOD_ID)
        //     {
        //         
        //     }
        //     
        //     return orig(self);
        // }
        //
        // private bool DeadSlugEatOrOnBack(On.Player.orig_CanIPutDeadSlugOnBack orig, Player self, Player pickUpCandidate)
        // {
        //     throw new NotImplementedException();
        // }

        private void EvilSpearThrow(On.Player.orig_ThrownSpear orig, Player self, Spear spear)
        {
            orig(self, spear);

            if (self.slugcatStats.name.value == MOD_ID)
            {
                BodyChunk firstChunk = spear.firstChunk;

                firstChunk.vel.y *= UnityEngine.Random.Range(0f, 1f);
                firstChunk.vel.x *= UnityEngine.Random.Range(-1f, 1f);
                spear.SetRandomSpin();
            }
        }

        private void NoPopcorn(ILContext il)
        {
            try
            {
                var c = new ILCursor(il);

                c.GotoNext(MoveType.After, 
                    x => x.MatchSub(),
                    x => x.MatchStfld(typeof(Player).GetField(nameof(Player.eatExternalFoodSourceCounter))),
                    x => x.MatchLdarg(0),
                    x => x.MatchLdfld(typeof(Player).GetField(nameof(Player.eatExternalFoodSourceCounter))),
                    x => x.MatchLdcI4(1),
                    x => x.MatchBge(out _));
                ILLabel emitTarget = c.MarkLabel();

                c.GotoNext(MoveType.Before,
                    x => x.MatchLdarg(0),
                    x => x.MatchLdcI4(1),
                    x => x.MatchCallOrCallvirt(typeof(Player).GetMethod(nameof(Player.AddFood))),
                    x => x.MatchLdarg(0),
                    x => x.MatchLdcI4(0x2D)); //int32 45
                c.Index += 3;
                ILLabel skipFoodTarget = c.MarkLabel();

                c.GotoLabel(emitTarget);
                c.Emit(OpCodes.Ldarg_0); //load the Player instance onto the stack.
                c.EmitDelegate<Func<Player, bool>>((self) =>
                { // Func will similarly follow the stack, the last type will be your return type
                    if (self.slugcatStats.name.value == MOD_ID) // Change this to whatever your code is
                    {
                        return true;
                    }
                    return false;
                });
                // Since the return type is on the stack we can use it here
                c.Emit(OpCodes.Brtrue, skipFoodTarget);


                //Logger.LogInfo(il.ToString());
                //UnityEngine.Debug.Log(il.ToString());

            }
            catch (Exception e)
            {
                Logger.LogError(e);
            }
        }

        private void EvilPlayerUpdates(On.Player.orig_Update orig, Player self, bool eu)
        {
            orig(self, eu);

            TrackRoomsPupsEntered(self);
            
            Sniff(self);
            
            UpdateRoughGrabState(self);

            if (_sniffing)
            {
                SniffUpdate(self);
            }
        }
        
        private void EvilJump(On.Player.orig_Jump orig, Player self)
        {
            orig(self);

            self.jumpBoost *= _extraJumpHeightMult;
        }

        private void UpdateRoughGrabState(Player self)
        {
            if (evilPupData.TryGetValue(self, out var pup))
            {
                if (self.grabbedBy.Count == 0)
                {
                    pup.BeingRoughGrabbed = false;
                }
            }
        }

        private void TrackRoomsPupsEntered(Player self)
        {
            try
            {
                if (!self.dead
                    && self.isNPC
                    && !self.AI.abstractAI.isTamed)
                {
                    _pupRoomTimes[self.abstractCreature.Room.index] = _worldTime;
                }
            }
            catch (Exception e)
            {
                Logger.LogError("An exception was caught and logged in TrackRoomsPupsEntered");
                Debug.LogException(e);
            }
        }
        
        private void Sniff(Player self)
        {
            if (self.slugcatStats.name.value == MOD_ID)
            {
                if ((ModManager.Watcher && self.input[0].spec)
                    || (self.input[0].pckp && self.input[0].mp))
                {
                    _sniffHeldSeconds += Time.deltaTime;
                    
                    if (_sniffHeldSeconds >= _SNIFF_HOLD_SECONDS && !_sniffing)
                    {
                        _sniffing = true;
                        _sniffHeldSeconds = 0;
                        self.Blink(100);
                        if (self.room != null)
                        {
                            self.room.PlaySound(EvilEnums.EvilSniff);
                            if (_pupRoomTimes.TryGetValue(self.room.abstractRoom.index, out float time))
                            {
                                float age = _worldTime - time;
                                Logger.LogInfo($"Found a scent trail in {self.room.abstractRoom.name}, age: {age} seconds");
                                Debug.Log($"Found a scent trail in {self.room.abstractRoom.name}, age: {age} seconds");
                                
                                PupTrailEffects(self.room, self.mainBodyChunk.pos, age);
                            }
                        }
                    }
                    else
                    {
                        //Debug.Log("[McEvil] Can't sniff yet!");
                        //self.Blink(10);
                    }
                }
                else
                {
                    _sniffHeldSeconds = 0f;
                }
            }
        }
        
        private void PupTrailEffects(Room room, Vector2 localPos, float age)
        {
            float fade = Mathf.InverseLerp(_maxAge, 0, age);
            int numSpawn = Mathf.RoundToInt(Mathf.Lerp(_minVoidSpawn, _maxVoidSpawn, fade));
            Vector2 spawnPos;

            Logger.LogInfo($"Void Spawn fade: {fade}");
            Logger.LogInfo($"Number of void spawn: {numSpawn}");

            try
            {
                for (int i = numSpawn; i > 0; i--)
                {
                    spawnPos = localPos + Custom.RNV() * UnityEngine.Random.Range(20f, 100f);

                    AbstractPhysicalObject abs = new(
                        room.world,
                        AbstractPhysicalObject.AbstractObjectType.VoidSpawn,
                        null,
                        room.GetWorldCoordinate(spawnPos),
                        room.game.GetNewID());
                    VoidSpawn spawn = new VoidSpawn(abs,
                        room.roomSettings.GetEffectAmount(RoomSettings.RoomEffect.Type.VoidMelt), false);
                    spawn.fade = fade;
                    spawn.behavior = new VoidSpawn.CircleSwarm(spawn, room);

                    abs.RealizeInRoom();
                }
            }
            catch (Exception e)
            {
                Logger.LogError("An exception occurred in PupTrailEffects and was logged");
                Debug.Log("[Evilslug] An exception was logged!");
                Debug.LogException(e);
            }
            
        }

        private void SniffUpdate(Player self)
        {
            _sniffedFor += Time.deltaTime;
            if (_sniffedFor >= _SNIFF_DURATION)
            {
                _sniffing = false;
            }
            
            if (self.graphicsModule != null)
            {
                GenericBodyPart head = (self.graphicsModule as PlayerGraphics).head;
                head.vel += Custom.RNV() * (UnityEngine.Random.value * 1.5f);
            }
        }
        
        private bool RoughGrabDoesntStun(On.Player.orig_IsCreatureImmuneToPlayerGrabStun orig, Player self, Creature grabCheck)
        {
            return (self.slugcatStats.name.value == MOD_ID && grabCheck is Player) ? false : orig(self, grabCheck);
        }
        
        private void PupMove(SlugNPCAI.orig_Move orig, MoreSlugcats.SlugNPCAI self)
        {
            orig(self);
        }
        
        private void PupUpdate(SlugNPCAI.orig_Update orig, MoreSlugcats.SlugNPCAI self)
        {
            orig(self);

            if (evilPupData.TryGetValue(self.cat, out var pup))
            {
                if (pup.LosingTrust
                    && self.friendTracker.friend != null
                    && self.friendTracker.friend is Player slugcat
                    && slugcat.slugcatStats.name.value == MOD_ID)
                {
                    self.cat.State.socialMemory.GetOrInitiateRelationship(slugcat.abstractCreature.ID).InfluenceTempFear(0.1f);
                }
            }
        }
        
        private void PupBehavior(SlugNPCAI.orig_DecideBehavior orig, MoreSlugcats.SlugNPCAI self)
        {
            orig(self);

            if (evilPupData.TryGetValue(self.cat, out var pup))
            {
                if (self.cat.grabbedBy.Count > 0
                    && self.cat.grabbedBy[0].grabber is Player player
                    && player.slugcatStats.name.value == MOD_ID
                    && pup.BeingRoughGrabbed)
                {
                    
                    if (EvilslugIsFriend(self))
                    {
                        pup.LosingTrust = true;
                    
                        //copied from slugnpc ai
                        if (self.heldWiggle == 0 && (double) self.creature.personality.energy > 0.6000000238418579 && (double) UnityEngine.Random.value < (double) Custom.LerpMap(self.creature.personality.energy, 0.6f, 1f, 1f / 400f, 0.01f))
                            self.heldWiggle = Mathf.RoundToInt((float) UnityEngine.Random.Range(100, 300));
                    }
                    else
                    {
                        pup.LosingTrust = false;
                    }
                }
            }
        }

        private bool EvilslugIsFriend(MoreSlugcats.SlugNPCAI pup)
        {
            if (pup.friendTracker.friend != null
                && pup.friendTracker.friend is Player slugcat
                && slugcat.slugcatStats.name.value == MOD_ID)
            {
                return true;
            }

            return false;
        }
    }
}