using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>Strings/*/Resources.resw, in the language of Windows.</summary>
internal sealed class Texts : ITexts
{
    private readonly ResourceMap map = new ResourceManager().MainResourceMap.GetSubtree("Resources");

    public bool Has(string key) => map.TryGetValue(key) is not null;
    public string this[string key] => map.TryGetValue(key)?.ValueAsString ?? key;
    public string Format(string key, params object[] values) => string.Format(CultureInfo.CurrentCulture, this[key], values);
}
