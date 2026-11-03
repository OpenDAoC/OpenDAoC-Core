using DOL.Database;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public static class BTExtensions
    {
        private static Random rng = new Random();

        public static void Shuffle<T>(this IList<T> list)
        {
            int n = list.Count;
            while (n > 1)
            {
                n--;
                int k = rng.Next(n + 1);
                T value = list[k];
                list[k] = list[n];
                list[n] = value;
            }
        }
        public static DbCoreCharacter GetCharacter(this DbAccount account, string id)
        {
            foreach (var character in account.Characters)
            {
                if (character.ObjectId == id) return character;
            }
            return null;
        }
    }
}
