using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Bard.App.Downloads;
using Bard.App.Library;

namespace Bard.App;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ScreenOrientation = ScreenOrientation.Portrait, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
	protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
	{
		if (!SystemDeleteRequest.HandleResult(requestCode, resultCode)
			&& !SystemWriteRequest.HandleResult(requestCode, resultCode)
			&& !AndroidFolderCovers.HandleResult(requestCode, resultCode, data))
		{
			base.OnActivityResult(requestCode, resultCode, data);
		}
	}
}
