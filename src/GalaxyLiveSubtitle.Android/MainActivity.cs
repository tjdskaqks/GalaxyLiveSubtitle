using Android.App;
using Android.OS;
using Android.Widget;

namespace GalaxyLiveSubtitle.Android;

[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true)]
public sealed class MainActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var textView = new TextView(this)
        {
            Text = "Galaxy Live Subtitle (On-Device Ready)"
        };

        SetContentView(textView);
    }
}
