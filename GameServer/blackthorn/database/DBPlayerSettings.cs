/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System;
using System.Threading;
using Blackthorn.GS.Experience;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// Bans table
    /// </summary>
    [DataTable(TableName = "player_settings")]
    public class DBPlayerSettings : DataObject
    {
        private string m_playerId;
        private long m_worldCmMoney;
        private long m_ExplorationExpThisLevel;


        [DataElement(AllowDbNull = false, Index = true)]
        [PrimaryKey]
        public string PlayerID
        {
            get
            {
                return m_playerId;
            }
            set
            {
                m_playerId = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public long WorldCMMoney
        {
            get
            {
                return m_worldCmMoney;
            }
            set
            {
                m_worldCmMoney = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public long CraftExpThisLevel
        { 
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long KeepReforgeExpThisLevel
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long EnhanceExpThisLevel
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public long ExplorationExpThisLevel
        {
            get
            {
                return m_ExplorationExpThisLevel;
            }
            set
            {
                m_ExplorationExpThisLevel = value;
            }
        }

        private string m_experienceSourceDataThisLevel = "{}";

        // Parsed ExperienceSourceDataThisLevel, updated in place on each XP gain and serialized only when the
        // property is read (saves, level records, reports). Database snapshots and Clone() are MemberwiseClone
        // copies that share this reference, so only the owning instance may use it.
        private readonly ExperienceSourceCache m_experienceSourceCache;

        public DBPlayerSettings()
        {
            m_experienceSourceCache = new ExperienceSourceCache(this);
        }

        [DataElement(AllowDbNull = false)]
        public string ExperienceSourceDataThisLevel
        {
            get
            {
                ExperienceSourceCache cache = m_experienceSourceCache;
                if (cache == null || !ReferenceEquals(cache.Owner, this))
                    return m_experienceSourceDataThisLevel;

                lock (cache.Lock)
                {
                    if (cache.Dirty)
                    {
                        m_experienceSourceDataThisLevel = cache.Breakdown.ToJson();
                        cache.Dirty = false;
                    }

                    return m_experienceSourceDataThisLevel;
                }
            }
            set
            {
                ExperienceSourceCache cache = m_experienceSourceCache;
                if (cache == null || !ReferenceEquals(cache.Owner, this))
                {
                    m_experienceSourceDataThisLevel = value;
                    return;
                }

                lock (cache.Lock)
                {
                    m_experienceSourceDataThisLevel = value;
                    cache.Breakdown = null;
                    cache.Dirty = false;
                }
            }
        }

        /// <summary>
        /// Adds one XP gain to ExperienceSourceDataThisLevel without re-parsing and re-serializing the JSON.
        /// </summary>
        public void RecordExperienceSource(in ExperienceSourceGain gain)
        {
            ExperienceSourceCache cache = m_experienceSourceCache;
            if (cache == null || !ReferenceEquals(cache.Owner, this))
            {
                ExperienceSourceBreakdown copy = ExperienceSourceBreakdown.FromJson(m_experienceSourceDataThisLevel);
                copy.Record(gain);
                m_experienceSourceDataThisLevel = copy.ToJson();
                return;
            }

            lock (cache.Lock)
            {
                cache.Breakdown ??= ExperienceSourceBreakdown.FromJson(m_experienceSourceDataThisLevel);
                cache.Breakdown.Record(gain);
                cache.Dirty = true;
            }
        }

        private sealed class ExperienceSourceCache(DBPlayerSettings owner)
        {
            public readonly DBPlayerSettings Owner = owner;
            public readonly Lock Lock = new();
            public ExperienceSourceBreakdown Breakdown;
            public bool Dirty;
        }

        [DataElement(AllowDbNull = false)]
        public long DownlevelExperienceThisLevel
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ExplorationItemsUsedThisLevel
        {
            get;
            set;
        }

        /// <summary>
        /// Realm points set aside for this character by Realm Point Sharing and not yet collected.
        /// Paid out and cleared the next time the character enters the world.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public long PendingSharedRealmPoints
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long PersonalBountyPool
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public long StealableBountyPool
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int TotalEffort
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastBountyUpdate
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidTotalEffort
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidPlayerKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidLordKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidGuardKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public int ThidMobKills
        {
            get;
            set;
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastThidUpdate
        {
            get;
            set;
        }
        [DataElement(AllowDbNull = false)]
        public bool ReceivedXPCurveFreeLevel { get; set; }

        [DataElement(AllowDbNull = false)]
        public bool OFBolsterEnabled { get; set; }

        [DataElement(AllowDbNull = false)]
        public int AutoTrinketFlags { get; set; }

        /// <summary>
        /// [BT] The launcher quickbar slot the client currently holds when it is a bolster one
        /// (Thidranki 4-6, Old Frontiers 7-9, by spec); 0 while the normal bars are loaded.
        /// See <see cref="DOL.GS.BolsterQuickbarService"/>.
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int BolsterQuickbarSlot { get; set; }

        /// <summary>
        /// [BT] Automatic backup styles of the bolster quickbar slots, as JSON {"4": "[...]", ...}; the
        /// normal bars keep theirs in the character row. See <see cref="DOL.GS.PlayerStyleComponent"/>.
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public string BolsterBackupStyles { get; set; }

        [DataElement(AllowDbNull = false)]
        public DateTime LastFSMReset
        {
            get;
            set;
        }
        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBPlayerExplored));

        }

    }
}
