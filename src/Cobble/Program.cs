using System.Threading;
using Cobble.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Cobble;

public static class Program
{
    // Custom entry point (see DISABLE_XAML_GENERATED_MAIN in Cobble.csproj) so a second launch
    // can wake the running box instead of starting another copy.
    [STAThread]
    static void Main(string[] args)
    {
        if (!SingleInstance.TryBecomePrimary())
        {
            SingleInstance.SignalRunningInstance();
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(callbackParams =>
        {
            // Required for async continuations when using a custom entry point.
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}
