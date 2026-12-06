using Sandbox.ModAPI;
using VRage.Game.Components;
using VRageMath;
using Sandbox.Game.Entities;
using VRage.Utils;
using System;
using System.Collections.Generic;
using VRage.Game.Entity;
using VRage.Game.ModAPI;
using Sandbox.Game.EntityComponents;
using Digi.Example_NetworkProtobuf;
using System.Linq;

namespace WCRadar
{
    public partial class Session : MySessionComponentBase
    {
        public static void ServerSendRequested(ulong playerID)
        {
            MyLog.Default.WriteLineAndConsole($"WC Radar: Client requested settings");
            Networking.SendToPlayer(new PacketSettings(Settings.Instance, ServerSettings.Instance), playerID);
        }
        private void UpdateLists()
        {
            try
            {
                if (Session == null || Session.Player == null || Session.Player.Character == null)
                {
                    controlledGrid = null;
                    trackedBlock = null;
                    trackedRWRBlock = null;
                    return;
                }
                var entity = Session.Player.Controller.ControlledEntity as MyCubeBlock;
                if (entity == null)
                {
                    controlledGrid = null;
                    if (serverEnforcement)
                    {
                        trackedBlock = null;
                        serverSuppress = true;
                    }
                    if(serverRWREnforcement)
                    {
                        trackedRWRBlock = null;
                        serverSuppressRWR = true;
                    }
                    focusTarget = null;
                    return;
                }
                else
                {
                    threatList.Clear();
                    obsList.Clear();
                    threatListCleaned.Clear();
                    obsListCleaned.Clear();
                    threatListEnt.Clear();
                    projInbound.Item1 = false;

                    controlledGrid = entity.CubeGrid;
                    
                    if (serverEnforcement)
                    {
                        if (trackedBlock != null && (!trackedBlock.IsWorking || !controlledGrid.IsPowerSwitchOn))
                        {
                            trackedBlock = null;
                            serverSuppress = true;
                        }
                        if (trackedBlock == null && tick % 300 == 0 && controlledGrid.IsPowerSwitchOn)
                        {
                            serverSuppress = true;
                            foreach (MyCubeBlock block in controlledGrid.GetFatBlocks())
                            {
                                if (block.BlockDefinition.Id.SubtypeName == null)
                                    continue;
                                if (block.IsWorking && ServerSettings.Instance.blockSubtypeList.Contains(block.BlockDefinition.Id.SubtypeName))
                                {
                                    trackedBlock = block;
                                    serverSuppress = false;
                                    break;
                                }
                            }
                        }
                    }
                    if (serverRWREnforcement)
                    {
                        if (trackedRWRBlock != null && (!trackedRWRBlock.IsWorking || !controlledGrid.IsPowerSwitchOn))
                        {
                            trackedRWRBlock = null;
                            serverSuppressRWR = true;
                        }
                        if (trackedRWRBlock == null && tick % 300 == 0 && controlledGrid.IsPowerSwitchOn)
                        {
                            serverSuppressRWR = true;
                            foreach (MyCubeBlock block in controlledGrid.GetFatBlocks())
                            {
                                if (block.BlockDefinition.Id.SubtypeName == null)
                                    continue;
                                if (block.IsWorking && ServerSettings.Instance.rwrSubtypeList.Contains(block.BlockDefinition.Id.SubtypeName))
                                {
                                    trackedRWRBlock = block;
                                    serverSuppressRWR = false;
                                    break;
                                }
                            }
                        }
                    }

                    if(!(serverSuppressRWR && serverSuppress))
                    {
                        wcAPi.GetSortedThreats(entity, threatList);
                        foreach (var threat in threatList)
                            threatListEnt.Add(threat.Item1);
                    }

                    if (!Settings.Instance.rwrDisable && !serverSuppressRWR)
                    {
                        foreach (var rwr in rwrDict.ToArray())
                        {
                            if (rwr.Key == null || rwr.Key.Closed || rwr.Key.MarkedForClose)
                                rwrDict.Remove(rwr.Key);
                        }

                        foreach (var threat in threatListEnt)
                        {
                            if (threat == null || threat.Closed || threat.MarkedForClose)
                            {
                                continue;
                            }

                            var focus = wcAPi.GetAiFocus(threat);
                            if (focus == null)
                            {
                                if (rwrDict.ContainsKey(threat))
                                    rwrDict.Remove(threat);
                                continue;
                            }

                            if (focus.GetTopMostParent() == controlledGrid.GetTopMostParent())
                            {
                                if (!rwrDict.ContainsKey(threat))
                                    rwrDict.Add(threat, tick);
                            }
                            else if (rwrDict.ContainsKey(threat))
                                rwrDict.Remove(threat);
                        }
                    }
                    
                    if (serverSuppress) return;
                    

                    var gridPos = controlledGrid.PositionComp.WorldAABB.Center;
                    var obsDistSqr = Settings.Instance.suppressObstructionDist * Settings.Instance.suppressObstructionDist;

                    if (Settings.Instance.enableMissileWarning || Settings.Instance.enableMissileSymbols || Settings.Instance.enableMissileLines)
                    {
                        projInbound = wcAPi.GetProjectilesLockedOn(entity);
                    }

                    if (Settings.Instance.enableLabelsThreat || Settings.Instance.enableLinesThreat || Settings.Instance.enableSymbolsThreat)
                    {
                        threatListCleaned = ValidateList(threatListEnt, true);
                    }

                    if (Settings.Instance.enableObstructions || Settings.Instance.enableAsteroids)
                    {
                        wcAPi.GetObstructions(entity, obsList);
                        obsListCleaned = ValidateList(obsList, false);
                    }                    
                }
            }
            catch (Exception e)
            {
                controlledGrid = null;
                MyLog.Default.Error($"[WC Radar] Well something went wrong in Update Lists{e}");
            }
        }
        
        private ICollection<ContactInfo> ValidateList(ICollection<MyEntity> list, bool isThreat)
        {
            var gridPos = controlledGrid.PositionComp.WorldAABB.Center;
            var obsDistSqr = Settings.Instance.suppressObstructionDist * Settings.Instance.suppressObstructionDist;
            ICollection<ContactInfo> ListCleaned = new List<ContactInfo>();
            ICollection<MyEntity> ListChecked = new List<MyEntity>();
            ICollection<MyEntity> ListTemp = new List<MyEntity>();
            var playerID = MyAPIGateway.Session.Player.IdentityId;

            foreach (var obj in list)
            {
                if (ListChecked.Contains(obj))
                    continue;
                ListChecked.Add(obj);

                if (!isThreat)
                {
                    var objPlanet = obj as MyPlanet;
                    if (objPlanet != null)
                        continue;
                    var objRoid = obj as MyVoxelBase;
                    if (objRoid != null)
                    {
                        if (!Settings.Instance.enableAsteroids)
                            continue;
                        if (Vector3D.DistanceSquared(obj.PositionComp.WorldAABB.Center, gridPos) < obsDistSqr)
                        {
                            var contactNotThreat = new ContactInfo();
                            contactNotThreat.entity = obj;
                            contactNotThreat.blockCount = int.MaxValue;
                            ListCleaned.Add(contactNotThreat);
                        }
                        continue;
                    }
                }
                IMyFaction contactFaction = null;
                var factionTag = "";
                var objGrid = obj as MyCubeGrid;
                if (objGrid == null)//Characters?
                {
                    var character = obj as IMyCharacter;
                    if (character == null) continue;
                    var contactChar = new ContactInfo();
                    var relation = MyIDModule.GetRelationPlayerPlayer(playerID, character.ControllerInfo.ControllingIdentityId);
                    contactChar.friendly = relation == MyRelationsBetweenPlayers.Self || relation == MyRelationsBetweenPlayers.Allies;
                    contactChar.enemy = relation == MyRelationsBetweenPlayers.Enemies;
                    if (!isThreat && contactChar.enemy)
                        continue;

                    contactChar.entity = obj;
                    contactChar.blockCount = int.MaxValue;
                    contactChar.tags = tagApi.GetTags(obj, character.ControllerInfo.ControllingIdentityId, isThreat);
                    ListCleaned.Add(contactChar);
                    continue;
                }
                else if (!Settings.Instance.enableObstructions)
                    continue;

                MyEntity addEnt = obj;
                if (Settings.Instance.suppressSubgrids)
                {
                    ListTemp.Clear();
                    foreach (var checkObj in list)
                    {
                        if (obj == checkObj || ListChecked.Contains(checkObj)) continue;
                        var checkGrid = checkObj as MyCubeGrid;

                        if (checkGrid != null && objGrid.IsInSameLogicalGroupAs(checkGrid))
                        {
                            ListTemp.Add(checkGrid);
                            ListChecked.Add(checkGrid);
                        }
                    }

                    if (ListTemp.Count > 0)
                    {
                        float largestSize = obj.PositionComp.LocalVolume.Radius;
                        foreach (var temp in ListTemp)
                        {
                            if (temp.PositionComp.LocalVolume.Radius > largestSize)
                            {
                                largestSize = temp.PositionComp.LocalVolume.Radius;
                                addEnt = temp;
                            }
                        }
                    }
                }

                bool noPowerFound = true;
                var gridIMy = addEnt as IMyCubeGrid;
                var gridMy = addEnt as MyCubeGrid;
                if (gridIMy.MarkedForClose || gridIMy.Closed) continue;
                var powerDist = (MyResourceDistributorComponent)gridIMy.ResourceDistributor;
                noPowerFound = powerDist.MaxAvailableResourceByType(GId, gridIMy) <= 0;
                if (Settings.Instance.hideUnpowered && noPowerFound)
                    continue;
                var contact = new ContactInfo();
                long gridOwner = 0;

                if (gridIMy.BigOwners != null && gridIMy.BigOwners.Count > 0)
                {
                    gridOwner = gridIMy.BigOwners[0];
                    contactFaction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(gridOwner);
                    factionTag = contactFaction != null ? contactFaction.Tag : "NONE";
                    var relation = MyIDModule.GetRelationPlayerPlayer(playerID, gridOwner);
                    contact.friendly = relation == MyRelationsBetweenPlayers.Self || relation == MyRelationsBetweenPlayers.Allies;
                    contact.enemy = relation == MyRelationsBetweenPlayers.Enemies;
                }                  

                contact.entity = addEnt;
                contact.noPower = noPowerFound;
                contact.factionTag = factionTag;
                contact.blockCount = gridMy.BlocksCount;
                contact.tags = tagApi.GetTags(addEnt, gridOwner, isThreat);
                ListCleaned.Add(contact);
            }

            return ListCleaned;
        }
    }
}

