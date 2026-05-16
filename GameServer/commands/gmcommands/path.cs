using System;
using System.Collections;
using DOL.Database;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&path",
        ePrivLevel.GM,
        "There are several path functions",
        "/path create - creates a new temporary path, deleting any existing temporary path",
        "/path load <pathname> - loads a path from db",
        "/path add [speedlimit] [wait time in second] - adds a point at the end of the current path",
        "/path insert <after step> [speedlimit] [wait time in second] - inserts a point after an existing pathpoint",
        "/path save <pathname> - saves a path to db",
        "/path travel - makes a target npc travel the current path",
        "/path test - spawns a temporary NPC at the start of the current path and runs it once",
        "/path stop - clears the path for a targeted npc and tells npc to walk to spawn",
        "/path speed [speedlimit] - sets the speed of all path nodes",
        "/path assigntaxiroute <Destination> - sets the current path as taxiroute on stablemaster",
        "/path hide - hides all path markers but does not delete the path",
        "/path delete - deletes the temporary path",
        "/path type - changes the paths type",
        "/path visualize - toggles path visualization for the selected NPC")]
    public class PathCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        protected string TEMP_PATH_FIRST = "TEMP_PATH_FIRST";
        protected string TEMP_PATH_LAST = "TEMP_PATH_LAST";
        protected string TEMP_PATH_OBJS = "TEMP_PATH_OBJS";
        protected string TEMP_PATH_TEST_NPC = "TEMP_PATH_TEST_NPC";

        private void CreatePathPointObject(GameClient client, PathPoint pp, int id)
        {
            //Create a new object
            GameStaticItem obj = new GameStaticItem();
            //Fill the object variables
            obj.X = pp.X;
            obj.Y = pp.Y;
            obj.Z = pp.Z + 1; // raise a bit off of ground level
            obj.CurrentRegion = client.Player.CurrentRegion;
            obj.Heading = client.Player.Heading;
            obj.Name = $"PP ({id})";
            obj.Model = 488;
            obj.Emblem = 0;
            obj.AddToWorld();

            ArrayList objs = client.Player.TempProperties.GetProperty<ArrayList>(TEMP_PATH_OBJS);
            if (objs == null)
                objs = new ArrayList();
            objs.Add(obj);
            client.Player.TempProperties.SetProperty(TEMP_PATH_OBJS, objs);
        }

        private void RemoveAllPathPointObjects(GameClient client)
        {
            ArrayList objs = client.Player.TempProperties.GetProperty<ArrayList>(TEMP_PATH_OBJS);
            if (objs == null)
                return;

            RemovePathPointObjects(client, objs);

            // clear the path point array
            objs.Clear();

            // remove all path properties
            client.Player.TempProperties.SetProperty(TEMP_PATH_OBJS, null);
            client.Player.TempProperties.SetProperty(TEMP_PATH_FIRST, null);
            client.Player.TempProperties.SetProperty(TEMP_PATH_LAST, null);
        }

        private void RemovePathPointObjects(GameClient client)
        {
            ArrayList objs = client.Player.TempProperties.GetProperty<ArrayList>(TEMP_PATH_OBJS);
            if (objs == null)
                return;

            RemovePathPointObjects(client, objs);
            objs.Clear();
            client.Player.TempProperties.SetProperty(TEMP_PATH_OBJS, null);
        }

        private void RemovePathPointObjects(GameClient client, ArrayList objs)
        {
            foreach (GameStaticItem obj in objs)
                obj.Delete();
        }

        private int RecreatePathPointObjects(GameClient client, PathPoint first)
        {
            RemovePathPointObjects(client);

            int len = 0;
            PathPoint pathPoint = first;

            while (pathPoint != null)
            {
                CreatePathPointObject(client, pathPoint, ++len);
                pathPoint = pathPoint.Next;
            }

            return len;
        }

        private bool TryParseSpeedAndWait(GameClient client, string[] args, int speedArgIndex, out short speedlimit, out int waittime)
        {
            speedlimit = 1000;
            waittime = 0;

            if (args.Length <= speedArgIndex)
                return true;

            if (!short.TryParse(args[speedArgIndex], out speedlimit))
            {
                DisplayMessage(client, "No valid speedlimit '{0}'!", args[speedArgIndex]);
                return false;
            }

            int waitArgIndex = speedArgIndex + 1;
            if (args.Length <= waitArgIndex)
                return true;

            if (!int.TryParse(args[waitArgIndex], out waittime))
            {
                DisplayMessage(client, "No valid wait time '{0}'!", args[waitArgIndex]);
                return false;
            }

            return true;
        }

        private PathPoint GetPathPointByStep(PathPoint first, int step)
        {
            int currentStep = 1;
            PathPoint pathPoint = first;

            while (pathPoint != null)
            {
                if (currentStep == step)
                    return pathPoint;

                currentStep++;
                pathPoint = pathPoint.Next;
            }

            return null;
        }

        private PathPoint ClonePathForTest(PathPoint first, short testSpeed)
        {
            PathPoint firstClone = null;
            PathPoint previousClone = null;
            PathPoint pathPoint = first;

            while (pathPoint != null)
            {
                PathPoint clone = new PathPoint(pathPoint.X, pathPoint.Y, pathPoint.Z, pathPoint.MaxSpeed <= 0 ? testSpeed : pathPoint.MaxSpeed, EPathType.Once)
                {
                    WaitTime = pathPoint.WaitTime
                };

                firstClone ??= clone;

                if (previousClone != null)
                {
                    previousClone.Next = clone;
                    clone.Prev = previousClone;
                }

                previousClone = clone;
                pathPoint = pathPoint.Next;
            }

            return firstClone;
        }

        private ushort GetPathHeading(PathPoint first)
        {
            if (first?.Next == null)
                return 0;

            return (ushort)first.GetHeading(first.Next);
        }

        private void PathHide(GameClient client)
        {
            ArrayList objs = client.Player.TempProperties.GetProperty<ArrayList>(TEMP_PATH_OBJS);
            if (objs == null)
                return;

            // remove the markers
            foreach (GameStaticItem obj in objs)
                obj.Delete();
        }

        private void PathCreate(GameClient client)
        {
            //Remove old temp objects
            RemoveAllPathPointObjects(client);

            PathPoint startpoint = new PathPoint(client.Player.X, client.Player.Y, client.Player.Z, 1000, EPathType.Once);
            client.Player.TempProperties.SetProperty(TEMP_PATH_FIRST, startpoint);
            client.Player.TempProperties.SetProperty(TEMP_PATH_LAST, startpoint);
            client.Player.Out.SendMessage("Path creation started! You can add new pathpoints via /path add now!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            CreatePathPointObject(client, startpoint, 1);
        }

        private void PathAdd(GameClient client, string[] args)
        {
            PathPoint path = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_LAST);
            if (path == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create first!");
                return;
            }

            short speedlimit = 1000;
            int waittime = 0;
            if (!TryParseSpeedAndWait(client, args, 2, out speedlimit, out waittime))
                return;

            PathPoint newpp = new PathPoint(client.Player.X, client.Player.Y, client.Player.Z, speedlimit, path.Type);
            newpp.WaitTime = waittime * 10;
            path.Next = newpp;
            newpp.Prev = path;
            client.Player.TempProperties.SetProperty(TEMP_PATH_LAST, newpp);

            int len = 0;
            while (path.Prev != null)
            {
                len++;
                path = path.Prev;
            }
            len += 2;
            CreatePathPointObject(client, newpp, len);
            DisplayMessage(client, "Pathpoint added. Current pathlength = {0}", len);
        }

        private void PathInsert(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplayMessage(client, "Usage: /path insert <after step> [speedlimit] [wait time in second]");
                return;
            }

            PathPoint first = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_FIRST);
            PathPoint last = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_LAST);
            if (first == null || last == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create or /path load first!");
                return;
            }

            if (!int.TryParse(args[2], out int afterStep) || afterStep < 1)
            {
                DisplayMessage(client, "No valid path step '{0}'!", args[2]);
                return;
            }

            if (!TryParseSpeedAndWait(client, args, 3, out short speedlimit, out int waittime))
                return;

            PathPoint after = GetPathPointByStep(first, afterStep);
            if (after == null)
            {
                DisplayMessage(client, "Path step {0} does not exist!", afterStep);
                return;
            }

            PathPoint next = after.Next;
            PathPoint newpp = new PathPoint(client.Player.X, client.Player.Y, client.Player.Z, speedlimit, after.Type);
            newpp.WaitTime = waittime * 10;
            newpp.Prev = after;
            newpp.Next = next;
            after.Next = newpp;

            if (next != null)
                next.Prev = newpp;
            else
                client.Player.TempProperties.SetProperty(TEMP_PATH_LAST, newpp);

            int len = RecreatePathPointObjects(client, first);
            DisplayMessage(client, "Pathpoint inserted after step {0}. Current pathlength = {1}", afterStep, len);
        }

        private void PathSpeed(GameClient client, string[] args)
        {
            if (args.Length < 3)
            {
                DisplayMessage(client, "No valid speedlimit '{0}'!", args[2]);
                return;
            }

            short speedlimit;
            try
            {
                speedlimit = short.Parse(args[2]);
            }
            catch
            {
                DisplayMessage(client, "No valid speedlimit '{0}'!", args[2]);
                return;
            }

            PathPoint pathpoint = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_FIRST);

            if (pathpoint == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create first!");
                return;
            }

            pathpoint.MaxSpeed = speedlimit;

            while (pathpoint.Next != null)
            {
                pathpoint = pathpoint.Next;
                pathpoint.MaxSpeed = speedlimit;
            }

            DisplayMessage(client, "All path points set to speed {0}!", args[2]);
        }

        private void PathTravel(GameClient client)
        {
            PathPoint path = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_LAST);
            if (client.Player.TargetObject == null || !(client.Player.TargetObject is GameNPC))
            {
                DisplayMessage(client, "You need to select a mob first!");
                return;
            }

            if (path == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create first!");
                return;
            }
            short speed = Math.Min(((GameNPC)client.Player.TargetObject).MaxSpeedBase, path.MaxSpeed);

            // clear any current path
            ((GameNPC)client.Player.TargetObject).CurrentPathPoint = null;

            // set the new path
            ((GameNPC)client.Player.TargetObject).CurrentPathPoint = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_FIRST);

            ((GameNPC)client.Player.TargetObject).MoveOnPath(speed);

            DisplayMessage(client, "{0} told to travel path!", client.Player.TargetObject.Name);

        }

        private void PathTest(GameClient client)
        {
            PathPoint first = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_FIRST);
            if (first == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create or /path load first!");
                return;
            }

            PathTestNPC previousNpc = client.Player.TempProperties.GetProperty<PathTestNPC>(TEMP_PATH_TEST_NPC);
            previousNpc?.Delete();

            short testSpeed = 350;
            PathPoint testPath = ClonePathForTest(first, testSpeed);
            if (testPath == null)
            {
                DisplayMessage(client, "Current path has no pathpoints!");
                return;
            }

            PathTestNPC npc = new PathTestNPC
            {
                Name = "Path Test Runner",
                GuildName = "Temporary path test",
                CurrentRegion = client.Player.CurrentRegion,
                X = testPath.X,
                Y = testPath.Y,
                Z = testPath.Z,
                Heading = GetPathHeading(testPath),
                Realm = eRealm.None,
                Level = 1,
                Model = 408,
                Size = 50,
                Flags = GameNPC.eFlags.PEACE,
                MaxSpeedBase = testSpeed,
                RespawnInterval = 0,
                CurrentPathPoint = testPath
            };

            if (!npc.AddToWorld())
            {
                DisplayMessage(client, "Failed to spawn path test NPC.");
                return;
            }

            client.Player.TempProperties.SetProperty(TEMP_PATH_TEST_NPC, npc);
            npc.StartPathTest(testSpeed);
            DisplayMessage(client, "Path test NPC spawned at step 1. It will die 10 seconds after reaching the end.");
        }

        private void PathStop(GameClient client)
        {
            if (client.Player.TargetObject == null || !(client.Player.TargetObject is GameNPC))
            {
                DisplayMessage(client, "You need to select a mob first!");
                return;
            }

            // clear any current path
            GameNPC npcTarget = (GameNPC)client.Player.TargetObject;
            npcTarget.CurrentPathPoint = null;
            npcTarget.ReturnToSpawnPoint(npcTarget.MaxSpeed);

            DisplayMessage(client, "{0} told to walk to spawn!", client.Player.TargetObject.Name);
        }

        private void PathType(GameClient client, string[] args)
        {
            PathPoint path = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_LAST);
            if (args.Length < 2)
            {
                DisplayMessage(client, "Usage: /path type <pathtype>");
                DisplayMessage(client, "Current path type is '{0}'", path.Type.ToString());
                DisplayMessage(client, "Possible pathtype values are:");
                DisplayMessage(client, String.Join(", ", Enum.GetNames(typeof(EPathType))));
                return;
            }
            if (path == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create or /path load first!");
                return;
            }

            EPathType pathType = EPathType.Once;
            try
            {
                pathType = (EPathType)Enum.Parse(typeof(EPathType), args[2], true);
            }
            catch
            {
                DisplayMessage(client, "Usage: /path type <pathtype>");
                DisplayMessage(client, "Current path type is '{0}'", path.Type.ToString());
                DisplayMessage(client, "PathType must be one of the following:");
                DisplayMessage(client, String.Join(", ", Enum.GetNames(typeof(EPathType))));
                return;
            }

            path.Type = pathType;
            PathPoint temp = path.Prev;
            while ((temp != null) && (temp != path))
            {
                temp.Type = pathType;
                temp = temp.Prev;
            }
            DisplayMessage(client, "Current path type set to '{0}'", path.Type.ToString());
        }

        private void PathLoad(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplayMessage(client, "Usage: /path load <pathname>");
                return;
            }

            string pathName = string.Join(" ", args, 2, args.Length - 2);
            PathPoint pathPoint = MovementMgr.LoadPath(pathName);

            if (pathPoint == null)
            {
                DisplayMessage(client, "Path '{0}' not found!", pathName);
                return;
            }

            RemoveAllPathPointObjects(client);
            DisplayMessage(client, "Path '{0}' loaded.", pathName);
            client.Player.TempProperties.SetProperty(TEMP_PATH_FIRST, pathPoint);
            int len = 0;
            PathPoint lastPathPoint;

            do
            {
                lastPathPoint = pathPoint;
                CreatePathPointObject(client, pathPoint, ++len);
                pathPoint = pathPoint.Next;
            } while (pathPoint != null);

            client.Player.TempProperties.SetProperty(TEMP_PATH_LAST, lastPathPoint);
        }

        private void PathSave(GameClient client, string[] args)
        {
            PathPoint path = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_LAST);
            if (args.Length < 3)
            {
                DisplayMessage(client, "Usage: /path save <pathname>");
                return;
            }

            if (path == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create first!");
                return;
            }

            string pathname = String.Join(" ", args, 2, args.Length - 2);
            MovementMgr.SavePath(pathname, path);
            DisplayMessage(client, "Path saved as '{0}'", pathname);
        }

        private void PathAssignTaxiRoute(GameClient client, string[] args)
        {
            PathPoint path = client.Player.TempProperties.GetProperty<PathPoint>(TEMP_PATH_LAST);
            if (args.Length < 2)
            {
                DisplayMessage(client, "Usage: /path assigntaxiroute <destination>");
                return;
            }

            if (path == null)
            {
                DisplayMessage(client, "No path created yet! Use /path create first!");
                return;
            }

            GameMerchant merchant = null;
            if (client.Player.TargetObject is GameStableMaster)
                merchant = client.Player.TargetObject as GameStableMaster;
            if (client.Player.TargetObject is GameBoatStableMaster)
                merchant = client.Player.TargetObject as GameBoatStableMaster;
            if (merchant == null)
            {
                DisplayMessage(client, "You must select a stable master to assign a taxi route!");
                return;
            }
            string target = String.Join(" ", args, 2, args.Length - 2); ;
            bool ticketFound = false;
            string ticket = "Ticket to " + target;
            // Most //
            // With the new horse system, the stablemasters are using the item.Id_nb to find the horse route in the database
            // So we have to save a path in the database with the Id_nb as a PathID
            // The following string will contain the item Id_nb if it is found in the merchant list
            string pathname = string.Empty;
            if (merchant.TradeItems != null)
            {
                foreach (DbItemTemplate template in merchant.TradeItems.GetAllItems())
                {
                    if (template != null && template.Name.ToLower() == ticket.ToLower())
                    {
                        ticketFound = true;
                        pathname = template.Id_nb;
                        break;
                    }

                }
            }
            if (!ticketFound)
            {
                DisplayMessage(client, "Stablemaster has no {0}!", ticket);
                return;
            }
            MovementMgr.SavePath(pathname, path);
            DisplayMessage(client, "Taxi route set to path '{0}'!", pathname);
        }

        private void TogglePathVisualization(GameClient client)
        {
            if (client.Player.TargetObject is not GameNPC npc)
                return;

            npc.movementComponent.TogglePathVisualization();
            DisplayMessage(client, "Toggling path visualization for {0} ({1})", npc.Name, npc.ObjectID);
        }

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLower())
            {
                case "create":
                {
                    PathCreate(client);
                    break;
                }
                case "add":
                {
                    PathAdd(client, args);
                    break;
                }
                case "insert":
                {
                    PathInsert(client, args);
                    break;
                }
                case "travel":
                {
                    PathTravel(client);
                    break;
                }
                case "test":
                {
                    PathTest(client);
                    break;
                }
                case "stop":
                {
                    PathStop(client);
                    break;
                }
                case "speed":
                {
                    PathSpeed(client, args);
                    break;
                }
                case "type":
                {
                    PathType(client, args);
                    break;
                }
                case "save":
                {
                    PathSave(client, args);
                    break;
                }
                case "load":
                {
                    PathLoad(client, args);
                    break;
                }
                case "assigntaxiroute":
                {
                    PathAssignTaxiRoute(client, args);
                    break;
                }
                case "hide":
                {
                    PathHide(client);
                    break;
                }
                case "delete":
                {
                    RemoveAllPathPointObjects(client);
                    break;
                }
                case "visualize":
                {
                    TogglePathVisualization(client);
                    break;
                }
                default:
                {
                    DisplaySyntax(client);
                    break;
                }
            }
        }

        private class PathTestNPC : GameNPC
        {
            private ECSGameTimer _pathEndCheckTimer;
            private ECSGameTimer _deathTimer;

            public void StartPathTest(short speed)
            {
                MoveOnPath(speed);
                _pathEndCheckTimer = new ECSGameTimer(this, CheckPathEnd, 500);
            }

            public override void Delete()
            {
                _pathEndCheckTimer?.Stop();
                _deathTimer?.Stop();
                base.Delete();
            }

            private int CheckPathEnd(ECSGameTimer timer)
            {
                if (ObjectState != eObjectState.Active || !IsAlive)
                    return 0;

                if (IsMovingOnPath || CurrentPathPoint != null)
                    return 500;

                _deathTimer = new ECSGameTimer(this, KillPathTestNpc, 10000);
                Say("Path test complete.");
                return 0;
            }

            private int KillPathTestNpc(ECSGameTimer timer)
            {
                if (ObjectState == eObjectState.Active && IsAlive)
                    Die(null);

                return 0;
            }
        }
    }
}