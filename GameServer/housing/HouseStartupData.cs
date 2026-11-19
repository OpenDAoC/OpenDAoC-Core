using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS.Housing;

/// <summary>One startup snapshot; discarded after houses own their loaded rows.</summary>
internal sealed class HouseStartupData
{
    private readonly Dictionary<int, List<DbHouseIndoorItem>> _indoor;
    private readonly Dictionary<int, List<DbHouseOutdoorItem>> _outdoor;
    private readonly Dictionary<int, List<DbHouseCharsXPerms>> _characters;
    private readonly Dictionary<int, List<DbHousePermissions>> _permissions;
    private readonly Dictionary<int, List<DbHouseHookPointItem>> _hooks;

    internal HouseStartupData(IObjectDatabase database, List<int> houseNumbers)
    {
        _indoor = Load<DbHouseIndoorItem>(database, houseNumbers, static row => row.HouseNumber);
        _outdoor = Load<DbHouseOutdoorItem>(database, houseNumbers, static row => row.HouseNumber);
        _characters = Load<DbHouseCharsXPerms>(database, houseNumbers, static row => row.HouseNumber);
        _permissions = Load<DbHousePermissions>(database, houseNumbers, static row => row.HouseNumber);
        _hooks = Load<DbHouseHookPointItem>(database, houseNumbers, static row => row.HouseNumber);
    }

    internal IReadOnlyList<DbHouseIndoorItem> Indoor(int house) => Get(_indoor, house);
    internal IReadOnlyList<DbHouseOutdoorItem> Outdoor(int house) => Get(_outdoor, house);
    internal IReadOnlyList<DbHouseCharsXPerms> Characters(int house) => Get(_characters, house);
    internal IReadOnlyList<DbHousePermissions> Permissions(int house) => Get(_permissions, house);
    internal IReadOnlyList<DbHouseHookPointItem> Hooks(int house) => Get(_hooks, house);

    private static IReadOnlyList<T> Get<T>(Dictionary<int, List<T>> rows, int house)
        => rows.TryGetValue(house, out List<T> values) ? values : Array.Empty<T>();

    private static Dictionary<int, List<T>> Load<T>(IObjectDatabase database, List<int> houses, Func<T, int> houseNumber) where T : DataObject
    {
        Dictionary<int, List<T>> result = new();
        if (houses.Count == 0) return result;
        foreach (T row in database.SelectObjects<T>(DB.Column("HouseNumber").IsIn(houses)))
        {
            int house = houseNumber(row);
            if (!result.TryGetValue(house, out List<T> values))
            {
                values = new();
                result.Add(house, values);
            }
            values.Add(row);
        }
        return result;
    }
}
