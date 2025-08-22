using ArcGIS.Desktop.Framework.Contracts;

namespace LateralRelocation
{
    internal class LateralToolDockPane_ShowButton : Button
    {
        protected override void OnClick()
        {
            LateralToolDockPaneViewModel.Show();
        }
    }
}