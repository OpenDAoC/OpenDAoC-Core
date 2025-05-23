using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public static class BTUtils
    {
        /// <summary>
        /// Will get the string value for a given enums value, this will
        /// only work if you assign the StringValue attribute to
        /// the items in your enum.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public static string GetStringValue(this Enum value)
        {
            // Get the type
            Type type = value.GetType();

            // Get fieldinfo for this type
            FieldInfo fieldInfo = type.GetField(value.ToString());

            // Get the stringvalue attributes
            StringValueAttribute[] attribs = fieldInfo.GetCustomAttributes(
                typeof(StringValueAttribute), false) as StringValueAttribute[];

            // Return the first if there was a match.
            return attribs.Length > 0 ? attribs[0].StringValue : null;
        }


        public static EPlayerAction PlayerActionFromString(string actionStr)
        {
            foreach (var val in Enum.GetValues(typeof(EPlayerAction)))
            {
                EPlayerAction valAction = (EPlayerAction)val;
                if (valAction.GetStringValue() == actionStr)
                {
                    return valAction;
                }
            }
            return EPlayerAction.None;
        }
        public static ETriggerResult TriggerResultFromString(string actionStr)
        {
            foreach (var val in Enum.GetValues(typeof(ETriggerResult)))
            {
                ETriggerResult valAction = (ETriggerResult)val;
                if (valAction.GetStringValue() == actionStr)
                {
                    return valAction;
                }
            }
            return ETriggerResult.None;
        }

        public static ETriggerOwnerType TriggerOwnerTypeFromString(string str)
        {
            foreach (var val in Enum.GetValues(typeof(ETriggerOwnerType)))
            {
                ETriggerOwnerType valAction = (ETriggerOwnerType)val;
                if (valAction.GetStringValue() == str)
                {
                    return valAction;
                }
            }
            return ETriggerOwnerType.None;
        }
    }
}
