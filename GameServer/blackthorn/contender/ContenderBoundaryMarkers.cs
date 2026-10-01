using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.AI.Brain;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Boundary marker NPC visible only to active contenders
    /// </summary>
    public class ContenderBoundaryMarkerNPC : GameNPC
    {
        private const byte MARKER_SIZE = 40;

        // Realm-specific models
        private const ushort ALBION_MARKER_MODEL = 408;
        private const ushort MIDGARD_MARKER_MODEL = 410;
        private const ushort HIBERNIA_MARKER_MODEL = 411;

        public ContenderBoundaryMarkerNPC() : base()
        {
            // Default constructor
        }

        public void Initialize(eRealm realm)
        {
            // Select model based on realm
            Model = realm switch
            {
                eRealm.Albion => ALBION_MARKER_MODEL,
                eRealm.Midgard => MIDGARD_MARKER_MODEL,
                eRealm.Hibernia => HIBERNIA_MARKER_MODEL,
                _ => HIBERNIA_MARKER_MODEL // Default fallback
            };

            Name = "";
            Level = 1;
            Size = MARKER_SIZE;
            Realm = eRealm.None;

            // Basic stats to prevent issues
            Constitution = 1;
            Strength = 1;
            MaxHealth = 1;
            Health = 1;

            // Make it non-interactable and without nameplate
            Flags = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.PEACE;

            // Set brain to prevent any AI behavior
            SetOwnBrain(new EffectNPCBrain());

            // Mark as not loaded from script
            LoadedFromScript = true;
        }

        /// <summary>
        /// Override visibility - only active contenders can see boundary markers
        /// </summary>
        public override bool IsVisibleTo(GameObject player)
        {
            return player is GamePlayer gp && ContenderHuntState.PlayerIsActive(gp) && base.IsVisibleTo(player);
        }

        /// <summary>
        /// Prevent any interaction
        /// </summary>
        public override bool Interact(GamePlayer player)
        {
            return false;
        }

        /// <summary>
        /// Prevent targeting
        /// </summary>
        public override bool IsAttackable => false;

        /// <summary>
        /// No examine messages
        /// </summary>
        public override IList GetExamineMessages(GamePlayer player)
        {
            return new ArrayList();
        }

        /// <summary>
        /// Override to prevent this NPC from being saved to database
        /// </summary>
        public override void SaveIntoDatabase()
        {
            // Do nothing - this is a temporary marker NPC
        }

        /// <summary>
        /// Override to prevent death processing
        /// </summary>
        public override void Die(GameObject killer)
        {
            // Do nothing - marker NPCs should not die normally
        }
    }

    /// <summary>
    /// Creates and destroys the perimeter markers that show hunting zone edges to active contenders.
    /// </summary>
    public static class ContenderBoundaryMarkers
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        // Boundary marker system - single set of markers visible to all active contenders
        private static readonly List<ContenderBoundaryMarkerNPC> _boundaryMarkers = new();
        private const int BOUNDARY_MARKER_COUNT = 1000;

        /// <summary>
        /// Creates boundary marker NPCs around the perimeter of all hunting zones across all realms.
        /// These markers are visible only to active contenders and indicate the hunting zone boundaries.
        /// Markers are realm-specific and always active.
        /// </summary>
        public static void CreateBoundaryMarkers()
        {
            // Clean up any existing markers first
            DestroyBoundaryMarkers();

            int totalMarkersCreated = 0;

            // Define realm-specific boundary zones
            var realmBoundaries = new List<(eRealm realm, ushort regionID, List<(int startX, int startY, int endX, int endY, string edgeName)> edges)>
            {
                // Hibernia - Emain Macha & Breifine
                (eRealm.Hibernia, 241, new List<(int, int, int, int, string)>
                {
                    (ContenderZones.BREIFINE_MIN_X, ContenderZones.BREIFINE_MIN_Y, ContenderZones.BREIFINE_MIN_X, ContenderZones.BREIFINE_MAX_Y, "West edge of Breifine"),
                    (ContenderZones.BREIFINE_MIN_X, ContenderZones.BREIFINE_MAX_Y, ContenderZones.BREIFINE_MAX_X, ContenderZones.BREIFINE_MAX_Y, "South edge of Breifine")
                }),

                // Albion - Pennine Mountains only (Hadrian's Wall is a pocket zone, no separate markers needed)
                (eRealm.Albion, 239, new List<(int, int, int, int, string)>
                {
                    // Pennine - South and West only (East is natural wall, North connects to Hadrian)
                    (ContenderZones.PENNINE_MIN_X, ContenderZones.PENNINE_MAX_Y, ContenderZones.PENNINE_MAX_X, ContenderZones.PENNINE_MAX_Y, "South edge of Pennine"),
                    (ContenderZones.PENNINE_MIN_X, ContenderZones.PENNINE_MIN_Y, ContenderZones.PENNINE_MIN_X, ContenderZones.PENNINE_MAX_Y, "West edge of Pennine")
                }),

                // Midgard - Jamtland Mountains & Odin's Gate
                (eRealm.Midgard, 240, new List<(int, int, int, int, string)>
                {
                    // Jamtland - East and South only (North is natural wall, West connects to Odin)
                    (ContenderZones.JAMTLAND_MAX_X, ContenderZones.JAMTLAND_MIN_Y, ContenderZones.JAMTLAND_MAX_X, ContenderZones.JAMTLAND_MAX_Y, "East edge of Jamtland"),
                    (ContenderZones.JAMTLAND_MIN_X, ContenderZones.JAMTLAND_MAX_Y, ContenderZones.JAMTLAND_MAX_X, ContenderZones.JAMTLAND_MAX_Y, "South edge of Jamtland")
                })
            };

            log.Info($"[CONTENDER] Creating boundary markers for all three realms ({BOUNDARY_MARKER_COUNT} per realm)");

            // Create markers for each realm
            foreach (var (realm, regionID, edges) in realmBoundaries)
            {
                // Calculate total perimeter for this realm
                double totalPerimeter = 0;
                foreach (var edge in edges)
                {
                    double length = Math.Sqrt(Math.Pow(edge.endX - edge.startX, 2) + Math.Pow(edge.endY - edge.startY, 2));
                    totalPerimeter += length;
                }

                int markersForRealm = 0;

                // Distribute markers proportionally along each edge
                foreach (var edge in edges)
                {
                    double edgeLength = Math.Sqrt(Math.Pow(edge.endX - edge.startX, 2) + Math.Pow(edge.endY - edge.startY, 2));
                    int markersForThisEdge = Math.Max(1, (int)(BOUNDARY_MARKER_COUNT * (edgeLength / totalPerimeter)));

                    for (int i = 0; i <= markersForThisEdge; i++)
                    {
                        try
                        {
                            // Calculate position along this edge
                            double t = i / (double)markersForThisEdge;
                            int markerX = edge.startX + (int)((edge.endX - edge.startX) * t);
                            int markerY = edge.startY + (int)((edge.endY - edge.startY) * t);
                            int markerZ = 0; // Ground level

                            // Create and initialize marker with realm-specific model
                            var marker = new ContenderBoundaryMarkerNPC();
                            marker.Initialize(realm);

                            // Set position
                            marker.X = markerX;
                            marker.Y = markerY;
                            marker.Z = markerZ;
                            marker.Heading = 0;
                            marker.CurrentRegionID = regionID;

                            // Add to world
                            if (marker.AddToWorld())
                            {
                                _boundaryMarkers.Add(marker);
                                markersForRealm++;
                            }
                            else
                            {
                                log.Warn($"[CONTENDER] Failed to add {realm} boundary marker on {edge.edgeName}");
                            }
                        }
                        catch (Exception ex)
                        {
                            log.Error($"[CONTENDER] Error creating {realm} boundary marker on {edge.edgeName}: {ex.Message}", ex);
                        }
                    }
                }

                totalMarkersCreated += markersForRealm;
                log.Info($"[CONTENDER] Created {markersForRealm} boundary markers for {realm}");
            }

            log.Info($"[CONTENDER] Successfully created {totalMarkersCreated} total boundary markers across all realms");
        }

        /// <summary>
        /// Destroys all boundary marker NPCs.
        /// Called when Taskmaster despawns or when recreating markers.
        /// </summary>
        public static void DestroyBoundaryMarkers()
        {
            if (_boundaryMarkers.Count == 0)
                return;

            log.Info($"[CONTENDER] Destroying {_boundaryMarkers.Count} boundary markers");

            foreach (var marker in _boundaryMarkers.ToList())
            {
                try
                {
                    if (marker != null)
                    {
                        marker.RemoveFromWorld();
                        marker.Delete();
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"[CONTENDER] Error destroying boundary marker: {ex.Message}", ex);
                }
            }

            _boundaryMarkers.Clear();
            log.Info("[CONTENDER] All boundary markers destroyed");
        }
    }
}
