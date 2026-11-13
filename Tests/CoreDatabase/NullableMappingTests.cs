using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using DOL.Database;
using DOL.Database.Attributes;
using DOL.Database.Handlers;
using MySqlConnector;
using NUnit.Framework;

namespace DOL.Tests.CoreDatabase
{
    [TestFixture]
    public class NullableMappingTests
    {
        private static IEnumerable<TestCaseData> NullableValues()
        {
            yield return new TestCaseData(nameof(NullableRow.When), "2026-11-13 11:50:08", new DateTime(2026, 11, 13, 11, 50, 8), "DATETIME", MySqlDbType.DateTime);
            yield return new TestCaseData(nameof(NullableRow.Count), 42L, 42, "INT(11)", MySqlDbType.Int32);
            yield return new TestCaseData(nameof(NullableRow.Enabled), (sbyte)1, true, "TINYINT(1)", MySqlDbType.Bit);
            yield return new TestCaseData(nameof(NullableRow.Ratio), 1.5d, 1.5f, "DOUBLE", MySqlDbType.Double);
            yield return new TestCaseData(nameof(NullableRow.Unsigned), 42L, 42UL, "BIGINT(20) UNSIGNED", MySqlDbType.UInt64);
            yield return new TestCaseData(nameof(NullableRow.Field), 42, 42L, "BIGINT(20)", MySqlDbType.Int64);
        }

        [Test]
        public void HousingTable_RegistersNullableRentReminderAsDateTime()
        {
            var handler = new DataTableHandler(typeof(DbHouse));
            var column = handler.Table.Columns[nameof(DbHouse.DiscordRentReminderLastPaid)];
            Assert.That(column.DataType, Is.EqualTo(typeof(DateTime)));
            Assert.That(column.AllowDBNull, Is.True);
            var binding = handler.FieldElementBindings.Single(b => b.ColumnName == column.ColumnName);
            Assert.That(new TestMySqlDatabase().Definition(binding, handler),
                Is.EqualTo("`DiscordRentReminderLastPaid` DATETIME DEFAULT NULL"));
        }

        [TestCaseSource(nameof(NullableValues))]
        public void NullableValues_MapSchemaReadAndWrite(string member, object databaseValue, object expected, string sqlType, MySqlDbType parameterType)
        {
            var handler = new DataTableHandler(typeof(NullableRow));
            var binding = handler.FieldElementBindings.Single(b => b.ColumnName == member);
            var database = new TestMySqlDatabase();
            Assert.That(binding.ValueType, Is.EqualTo(typeof(Nullable<>).MakeGenericType(expected.GetType())));
            Assert.That(handler.Table.Columns[member].DataType, Is.EqualTo(expected.GetType()));
            Assert.That(handler.Table.Columns[member].AllowDBNull, Is.True);
            Assert.That(database.Definition(binding, handler), Is.EqualTo($"`{member}` {sqlType} DEFAULT NULL"));

            var row = new NullableRow();
            database.Read(row, binding, databaseValue);
            Assert.That(binding.GetValue(row), Is.EqualTo(expected));
            database.Insert(handler, row);
            var parameter = database.Parameters.Single(p => p.Name == "@" + member);
            Assert.That(parameter.ValueType, Is.EqualTo(expected.GetType()));
            Assert.That(parameter.Value, Is.EqualTo(expected));
            Assert.That(((MySqlParameter)database.Parameter(parameter)).MySqlDbType, Is.EqualTo(parameterType));

            database.Read(row, binding, DBNull.Value);
            Assert.That(binding.GetValue(row), Is.Null);
            database.Insert(handler, row);
            parameter = database.Parameters.Single(p => p.Name == "@" + member);
            Assert.That(parameter.Value, Is.Null);
            Assert.That(((MySqlParameter)database.Parameter(parameter)).MySqlDbType, Is.EqualTo(parameterType));
        }

        [Test]
        public void JsonNullableValue_RetainsJsonStorageAndDeclaredType()
        {
            var handler = new DataTableHandler(typeof(NullableRow));
            var binding = handler.FieldElementBindings.Single(b => b.ColumnName == nameof(NullableRow.JsonCount));
            var database = new TestMySqlDatabase();
            var row = new NullableRow();
            Assert.That(handler.Table.Columns[binding.ColumnName].DataType, Is.EqualTo(typeof(string)));
            Assert.That(database.Definition(binding, handler), Is.EqualTo("`JsonCount` LONGTEXT DEFAULT NULL"));
            database.Read(row, binding, "42");
            Assert.That(row.JsonCount, Is.EqualTo(42));
            database.Insert(handler, row);
            var parameter = database.Parameters.Single(p => p.Name == "@JsonCount");
            Assert.That(parameter.ValueType, Is.EqualTo(typeof(string)));
            Assert.That(parameter.Value, Is.EqualTo("42"));
        }

        [Test]
        public void SqliteNullableValues_UseUnderlyingSchemaAndConversion()
        {
            var handler = new DataTableHandler(typeof(NullableRow));
            var database = new TestSqliteDatabase();
            var when = handler.FieldElementBindings.Single(b => b.ColumnName == nameof(NullableRow.When));
            var unsigned = handler.FieldElementBindings.Single(b => b.ColumnName == nameof(NullableRow.Unsigned));
            Assert.That(database.Definition(when, handler), Is.EqualTo("`When` DATETIME DEFAULT NULL"));
            Assert.That(database.Definition(unsigned, handler), Is.EqualTo("`Unsigned` UNSIGNED BIGINT(20) DEFAULT NULL"));
            var row = new NullableRow();
            database.Read(row, unsigned, -1L);
            Assert.That(row.Unsigned, Is.EqualTo(ulong.MaxValue));
            database.Read(row, unsigned, DBNull.Value);
            Assert.That(row.Unsigned, Is.Null);
            database.Read(row, when, DBNull.Value);
            Assert.That(row.When, Is.Null);
        }

        [DOL.Database.Attributes.DataTable(TableName = "nullable_mapping_test")]
        public class NullableRow : DataObject
        {
            [DataElement(AllowDbNull = true)] public DateTime? When { get; set; } = DateTime.MinValue;
            [DataElement(AllowDbNull = true)] public int? Count { get; set; }
            [DataElement(AllowDbNull = true)] public bool? Enabled { get; set; }
            [DataElement(AllowDbNull = true)] public float? Ratio { get; set; }
            [DataElement(AllowDbNull = true)] public ulong? Unsigned { get; set; }
            [DataElement(AllowDbNull = true)] public long? Field;
            [DataElement(AllowDbNull = true, Json = true)] public int? JsonCount { get; set; }
        }

        private sealed class TestMySqlDatabase : MySqlObjectDatabase
        {
            public TestMySqlDatabase() : base(string.Empty) { }
            public QueryParameter[] Parameters { get; private set; }
            public string Definition(ElementBinding binding, DataTableHandler handler) => GetColumnDefinition(binding, handler);
            public void Read(DataObject row, ElementBinding binding, object value) => DatabaseSetValue(row, binding, value);
            public DbParameter Parameter(QueryParameter parameter) => ConvertToDBParameter(parameter);
            public void Insert(DataTableHandler handler, DataObject row) => Assert.That(AddObjectImpl(handler, new[] { row }).Single(), Is.True);
            protected override IEnumerable<int> ExecuteNonQueryImpl(string command, IEnumerable<IEnumerable<QueryParameter>> parameters)
            {
                foreach (var batch in parameters)
                {
                    Parameters = batch.ToArray();
                    yield return 1;
                }
            }
        }

        private sealed class TestSqliteDatabase : SqliteObjectDatabase
        {
            public TestSqliteDatabase() : base(string.Empty) { }
            public string Definition(ElementBinding binding, DataTableHandler handler) => GetColumnDefinition(binding, handler);
            public void Read(DataObject row, ElementBinding binding, object value) => DatabaseSetValue(row, binding, value);
        }
    }
}
