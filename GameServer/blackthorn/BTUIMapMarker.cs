using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class BTUIMapMarker
    {
        public string id
        {
            get;
            set;
        }
        public string name
        {
            get;
            set;
        }

        public string type
        {
            get;
            set;
        }

        public int x {
            get;
            set;
        }
        public int y
        {
            get;
            set;
        }
        public int z
        {
            get;
            set;
        }
        public ushort heading
        {
            get;
            set;
        }
        public ushort? zoneId
        {
            get;
            set;
        }
        public string objectId
        {
            get;
            set;
        }
        public object metadata
        {
            get;
            set;
        }
        public int questId
        {
            get;
            set;
        }
        public int questStepId
        {
            get;
            set;
        }
    }
    public enum EMapMarkerType : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("Boss")]
        Boss = 1,

        [StringValue("QuestAccept")]
        QuestAccept = 2,

        [StringValue("QuestFinish")]
        QuestFinish = 3,
        [StringValue("MainPlayer")]
        MainPlayer = 4,

        [StringValue("GroupMember")]
        GroupMember = 26,

        [StringValue("QuestCurrent")]
        QuestCurrent = 5,

        [StringValue("QuestStepGoal")]
        QuestStepGoal = 6,

        [StringValue("Town")]
        Town = 7,

        [StringValue("Keep")]
        Keep = 8,

        [StringValue("Dungeon")]
        Dungeon = 9,


        [StringValue("Dot")]
        Dot = 10,


        [StringValue("PortCamp")]
        PortCamp = 11,

        [StringValue("EchoCamp")]
        EchoCamp = 12,

        [StringValue("ClassTrainer")]
        ClassTrainer = 13,

        [StringValue("PoisonMerchant")]
        PoisonMerchant = 14,

        [StringValue("PotionMerchant")]
        PotionMerchant = 25,

        [StringValue("ArrowMerchant")]
        ArrowMerchant = 15,

        [StringValue("Gravestone")]
        Gravestone = 16,

        [StringValue("DyeMerchant")]
        DyeMerchant = 17,

        [StringValue("Healer")]
        Healer = 18,

        [StringValue("BindStone")]
        BindStone = 19,

        [StringValue("Recharger")]
        Recharger = 20,

        [StringValue("EmptyLot")]
        EmptyLot = 21,

        [StringValue("SupplyCamp")]
        SupplyCamp = 22,

        [StringValue("ScoutCamp")]
        ScoutCamp = 23,

        [StringValue("MapPing")]
        MapPing = 24,
    }
}
