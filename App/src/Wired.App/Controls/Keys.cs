using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;

namespace Wired.Desktop.Controls;

internal static class Keys
{
    public static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
