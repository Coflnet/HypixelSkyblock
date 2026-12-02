using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using Coflnet;
using Microsoft.Extensions.Logging;

namespace dev
{
    public class Logger
    {
        public static Logger Instance { get; }
        public static ILoggerFactory Factory { get; }

        /// <summary>Longest single message kept for console and activity. Diagnostic dumps (settings of a report) are large on purpose.</summary>
        public const int MaxMessageLength = 1_000_000;
        /// <summary>Most log events stored on one activity, they are held in memory until the request ends.</summary>
        public const int MaxActivityEvents = 256;
        /// <summary>Most message characters stored on one activity in total.</summary>
        public const int MaxActivityChars = 1_000_000;

        private sealed class ActivityLog
        {
            public int Events;
            public long Chars;
            public bool Closed;
        }

        private static readonly ConditionalWeakTable<Activity, ActivityLog> activityLogs = new();

        static Logger()
        {
            Instance = new Logger();
            Factory = LoggerFactory.Create(b => b.AddConsole());
        }

        public void Log(string message)
        {
            message = Truncate(message);
            System.Console.WriteLine("Info: " + message);
            LogToActivity(message);
        }

        public void Error(string message)
        {
            message = Truncate(message);
            System.Console.WriteLine("Error: " + message);
            LogToActivity(message);
            Activity.Current?.SetTag("error", true);
        }

        internal static string Truncate(string message)
        {
            if (message == null || message.Length <= MaxMessageLength)
                return message;
            return string.Concat(message.AsSpan(0, MaxMessageLength), "... [truncated ", (message.Length - MaxMessageLength).ToString(), " chars]");
        }

        private static void LogToActivity(string message)
        {
            var activity = Activity.Current;
            if (activity == null)
                return;
            var stored = Reserve(activity, message);
            if (stored == null)
                return;
            activity.AddEvent(new("log", default, new(new Dictionary<string, object> { { "message", stored } })));
        }

        /// <summary>The text to store for the next event, a limit marker once for the first one over the limits, null afterwards.</summary>
        private static string Reserve(Activity activity, string message)
        {
            message ??= "";
            var log = activityLogs.GetValue(activity, _ => new());
            lock (log)
            {
                if (log.Closed)
                    return null;
                if (log.Events >= MaxActivityEvents || log.Chars >= MaxActivityChars)
                {
                    log.Closed = true;
                    return $"log limited to {MaxActivityEvents} events and {MaxActivityChars} characters per activity, further ones are dropped";
                }
                var left = MaxActivityChars - log.Chars;
                if (message.Length > left)
                    message = string.Concat(message.AsSpan(0, (int)left), "... [truncated ", (message.Length - left).ToString(), " chars]");
                log.Events++;
                log.Chars += message.Length;
                return message;
            }
        }

        public void Info(string message)
        {
            Log(message);
        }


        public void Error(System.Exception error, string message = null)
        {
            if (message != null)
                Error(message);
            Error(error.ToString());
        }
    }
}