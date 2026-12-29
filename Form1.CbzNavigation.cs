using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    public partial class Form1 : Form, INavigationActions
    {
        internal async Task<bool> SwitchToNextCbxAsync()
        {
            return await CbzFormBridge.SwitchToNextAsync(this).ConfigureAwait(false);
        }

        internal async Task<bool> SwitchToPreviousCbxAsync()
        {
            return await CbzFormBridge.SwitchToPreviousAsync(this).ConfigureAwait(false);
        }

        internal void ScheduleNavigationCbzPreload()
        {
            CbzFormBridge.ScheduleNavigationPreload(this);
        }

        internal int BeginCbzLoadGeneration()
        {
            return System.Threading.Interlocked.Increment(ref _cbzLoadGeneration);
        }

        internal bool IsLatestCbzLoadGeneration(int generation)
        {
            return generation == System.Threading.Volatile.Read(ref _cbzLoadGeneration);
        }

        internal System.Threading.SemaphoreSlim VolumeTransitionGate => _volumeTransitionGate;
    }
}
