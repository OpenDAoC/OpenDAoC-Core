using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class ItemPropertyMatrix
    {
        public ConcurrentDictionary<string, double> ItemProbablities { get; set; }

        public double GetItemProbability(string idNb)
        {
            ItemProbablities.TryGetValue(idNb, out double prob);
            return prob;
        }

    }
}
