using log4net.Appender;
using log4net.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class CustomErrorAppender : AppenderSkeleton
    {
        protected override void Append(LoggingEvent loggingEvent)
        {
            Console.WriteLine($"oooooooo");
            if (loggingEvent.Level == Level.Error)
            {
                // Your special logic here
                HandleError(loggingEvent);
            }
        }

        private void HandleError(LoggingEvent loggingEvent)
        {
            // Example special logic: log to a different system, send an alert, etc.
            var message = RenderLoggingEvent(loggingEvent);
            // Implement your custom logic here
            Console.WriteLine($"Error logged: {message}");
        }
    }
}
