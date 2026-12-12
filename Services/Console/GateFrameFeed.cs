using PakClear.Common;
using PakClear.DSA.PriorityQueue;
using PakClear.Models;
using PakClear.Services;
using PakClear.Services.Audit;
using PakClear.Services.Auth;
using PakClear.Services.Console;
using PakClear.ViewModels;
using PakClear.Views;
using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Media;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Timers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;
using static System.Net.Mime.MediaTypeNames;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace PakClear.Services.Console
{
    /// <summary>
    /// Thread-safe static event bus for live JPEG camera frames from airport e-gates.
    /// Kiosks call Publish(gateId, jpegBytes); the Officer Console subscribes to FrameCaptured.
    /// </summary>
    public static class GateFrameFeed
    {
        private static readonly object _eventLock = new();
        private static Action<string, byte[]>? _frameCaptured;

        /// <summary>
        /// Fired whenever a gate publishes a new JPEG frame (gateId, jpegBytes).
        /// </summary>
        public static event Action<string, byte[]>? FrameCaptured
        {
            add
            {
                lock (_eventLock)
                {
                    _frameCaptured += value;
                }
            }
            remove
            {
                lock (_eventLock)
                {
                    _frameCaptured -= value;
                }
            }
        }

        /// <summary>
        /// Publishes a JPEG frame for a specific gate in a thread-safe manner.
        /// </summary>
        public static void Publish(string gateId, byte[] jpegBytes)
        {
            if (string.IsNullOrWhiteSpace(gateId) || jpegBytes == null || jpegBytes.Length == 0)
                return;

            Action<string, byte[]>? handlers;
            lock (_eventLock)
            {
                handlers = _frameCaptured;
            }

            handlers?.Invoke(gateId, jpegBytes);
        }
    }
}

