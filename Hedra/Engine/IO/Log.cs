/*
 * Created by SharpDevelop.
 * User: maxi
 * Date: 29/09/2016
 * Time: 03:31 p.m.
 * 
 * To change this template use Tools | Options | Coding | Edit Standard Headers.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Hedra.Engine.IO
{
    /// <summary>
    ///     Description of Log.
    /// </summary>
    public static class Log
    {
        /* HEDRA_LOG_MS=1 adds milliseconds to log timestamps (startup profiling). */
        private static readonly bool PreciseTimestamps = Environment.GetEnvironmentVariable("HEDRA_LOG_MS") == "1";

        private static readonly string LogsPath;
        private static readonly object _lock;
        private static StreamWriter _writer;

        static Log()
        {
            var log = Game.GameLoader.LogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(log));
            if (File.Exists(log)) File.Delete(log);
            _lock = new object();
            _writer = new StreamWriter(new FileStream(log, FileMode.OpenOrCreate)) { AutoFlush = true };
            //Console.SetOut(_writer);
        }
        
        public static void WriteToFile(object Text)
        {
            lock (_lock)
            {
                _writer.Write(Text.ToString());
            }
        }

        public static void Write(object Text)
        {
            var newText =
                (PreciseTimestamps ? $"[{DateTime.Now:HH:mm:ss.fff}] {Text}" : $"[{DateTime.Now:HH:mm:ss}] {Text}");
            WriteToFile(newText);
            //Console.Write(newText);
        }

        public static void Write(object Text, ConsoleColor Color)
        {
            //Console.ForegroundColor = Color;
            Write(Text);
            //Console.ForegroundColor = ConsoleColor.Gray;
        }

        public static void WriteLine(object Line)
        {
            Write(Line + Environment.NewLine);
        }

        public static void WriteLine(string Text, LogType Type)
        {
            //var oldType = _currentType;
            //_currentType = Type;
            WriteLine(Text);
            //_currentType = oldType;
        }

        public static void WriteLine(string Format, params object[] Args)
        {
            for (var i = 0; i < Args.Length; i++) Format = Format.Replace("{" + i + "}", Args[i].ToString());
            Write(Format + Environment.NewLine);
        }

        public static void WriteResult(bool Condition, string Text)
        {
            if (Condition)
            {
                //Console.ForegroundColor = ConsoleColor.DarkGreen;
                WriteLine("[SUCCESS] " + Text);
            }
            else
            {
                //Console.ForegroundColor = ConsoleColor.DarkRed;
                WriteLine("[FAILURE] " + Text);
            }

            //Console.ForegroundColor = ConsoleColor.Gray;
        }

        public static void WriteWarning(string Text)
        {
            //Console.ForegroundColor = ConsoleColor.Yellow;
            WriteLine($"[WARNING] {Text}");
            //Console.ForegroundColor = ConsoleColor.Gray;
        }
        
        public static void FlushAndClose()
        {
            lock (_lock)
            {
                _writer.Flush();
                _writer.Close();
            }
        }
    }

    public enum LogType
    {
        Normal,
        IO,
        System,
        WorldBuilding,
        MaxEnums
    }
}