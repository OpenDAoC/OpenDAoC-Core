using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;

namespace DOL.GS.Tests
{
    public class TestGameServer : GameServer
    {
        protected override IObjectDatabase DataBaseImpl { get; } = DispatchProxy.Create<IObjectDatabase, EmptyDatabase>();

        // The static constructor of `GameObject` reads from the database. Must be called before a test creates any game object.
        public static void InitializeGameObject()
        {
            GameServer previous = Instance;
            LoadTestDouble(new TestGameServer());

            try
            {
                RuntimeHelpers.RunClassConstructor(typeof(GameObject).TypeHandle);
            }
            finally
            {
                LoadTestDouble(previous);
            }
        }

        public class EmptyDatabase : DispatchProxy
        {
            protected override object Invoke(MethodInfo targetMethod, object[] args)
            {
                if (targetMethod.Name != nameof(IObjectDatabase.SelectAllObjects))
                    throw new NotSupportedException(targetMethod.Name);

                return Activator.CreateInstance(targetMethod.ReturnType);
            }
        }
    }
}
