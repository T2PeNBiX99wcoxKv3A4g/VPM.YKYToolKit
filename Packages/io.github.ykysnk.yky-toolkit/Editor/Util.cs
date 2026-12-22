using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static class Util
    {
        /// <summary>
        ///     Runs CPU or I/O work off the main thread with below-normal priority, then resumes on the main thread so
        ///     Unity UI stays responsive while background editor tools run.
        /// </summary>
        internal static async UniTask<T> RunOnBackgroundThread<T>(Func<T> work, CancellationToken cancellationToken = default)
        {
            return await UniTask.RunOnThreadPool(() =>
            {
                var thread = Thread.CurrentThread;
                var previousPriority = thread.Priority;
                var changed = false;
                try
                {
                    try
                    {
                        thread.Priority = System.Threading.ThreadPriority.BelowNormal;
                        changed = true;
                    }
                    catch (Exception)
                    {
                        // Some platforms do not allow changing thread priority.
                    }

                    return work();
                }
                finally
                {
                    if (changed)
                    {
                        try { thread.Priority = previousPriority; }
                        catch (Exception) { }
                    }
                }
            }, true, cancellationToken);
        }

        internal const string Name = "YKYToolkit";

        private const int Separator = 11 * 2;
        internal const int One = 10;
        internal const int Two = One + Separator;
        internal const int Three = Two + Separator;
        internal const int Four = Three + Separator;
        internal const int Five = Four + Separator;

        internal const int One2 = 1000;
        internal const int Two2 = One2 + Separator;
        internal const int Three2 = Two2 + Separator;

        internal const int One3 = 500;
        internal const int Two3 = One3 + Separator;
        internal const int Three3 = Two3 + Separator;

        internal const long StopwatchWaitElapsedMilliseconds = 30;

        // Refs: https://discussions.unity.com/t/how-to-execute-menuitem-for-multiple-objects-once/91492/5
        internal static bool ShouldExecute(MenuCommand menuCommand)
        {
            if (menuCommand.context == null) return true;
            var obj1 = menuCommand.context switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null
            };
            var obj2 = Selection.activeObject switch
            {
                GameObject gameObject => gameObject,
                Component component => component.gameObject,
                _ => null
            };
            return obj1 == obj2;
        }
    }
}