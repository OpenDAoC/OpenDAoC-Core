using System;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    [TestFixture]
    public class UT_GameServiceUtils
    {
        [Test]
        public void HandleServiceException_ShouldInvokeHandlerOnServiceObject()
        {
            TestExceptionHandlerServiceObject serviceObject = new();
            Exception exception = new InvalidOperationException("Test");

            GameServiceUtils.HandleServiceException(exception, "TestService", serviceObject);

            Assert.Multiple(() =>
            {
                Assert.That(serviceObject.HandledException, Is.SameAs(exception));
                Assert.That(serviceObject.HandledServiceName, Is.EqualTo("TestService"));
            });
        }

        [Test]
        public void HandleServiceException_ShouldNotThrowWhenHandlerThrows()
        {
            TestExceptionHandlerServiceObject serviceObject = new()
            {
                HandlerException = new InvalidOperationException("Handler")
            };

            Assert.DoesNotThrow(() => GameServiceUtils.HandleServiceException(new InvalidOperationException("Test"), "TestService", serviceObject));
        }

        private sealed class TestExceptionHandlerServiceObject : IServiceObject<TestExceptionHandlerServiceObject>
        {
            public ServiceObjectId ServiceObjectId { get; }
            public Exception HandledException { get; private set; }
            public string HandledServiceName { get; private set; }
            public Exception HandlerException { get; init; }

            public TestExceptionHandlerServiceObject()
            {
                ServiceObjectId = ServiceObjectFactory.CreateId(this);
            }

            public void HandleCriticalServiceException(Exception exception, string serviceName)
            {
                HandledException = exception;
                HandledServiceName = serviceName;

                if (HandlerException != null)
                    throw HandlerException;
            }
        }
    }
}
