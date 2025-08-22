using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Mapping;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LateralRelocation
{
    internal class PipeSelectionMapTool : MapTool
    {
        public enum SelectionType { MainPipe, LateralPipe }

        private readonly SelectionType _selectionType;
        private readonly LateralToolDockPaneViewModel _viewModel;

        public PipeSelectionMapTool(SelectionType type, LateralToolDockPaneViewModel viewModel)
        {
            _selectionType = type;
            _viewModel = viewModel;
            IsSketchTool = true;
            SketchType = SketchGeometryType.Point;
            SketchOutputMode = SketchOutputMode.Map;
            UseSnapping = true;
        }

        protected override Task<bool> OnSketchCompleteAsync(Geometry geometry)
        {
            if (!(geometry is MapPoint clickPoint))
                return Task.FromResult(false);

            try
            {
                // Create selection buffer around click point
                var selectionGeometry = GeometryEngine.Instance.Buffer(clickPoint, 10.0);
                var features = ActiveMapView.GetFeatures(selectionGeometry);
                var featureDict = features.ToDictionary();

                // Find pipe layers
                var pipeLayer = featureDict.Keys
                    .OfType<FeatureLayer>()
                    .FirstOrDefault(layer =>
                        layer.Name.Contains("pipe", StringComparison.OrdinalIgnoreCase) ||
                        layer.Name.Contains("sewer", StringComparison.OrdinalIgnoreCase));

                if (pipeLayer == null || featureDict[pipeLayer].Count == 0)
                {
                    UpdateStatus("No pipe feature found at click location");
                    return Task.FromResult(false);
                }

                var selectedOID = featureDict[pipeLayer].First();
                UpdateStatus($"Selected pipe feature (OID: {selectedOID})");

                return Task.FromResult(true);
            }
            catch (Exception ex)
            {
                UpdateStatus($"Selection error: {ex.Message}");
                return Task.FromResult(false);
            }
        }

        private void UpdateStatus(string message)
        {
            if (_selectionType == SelectionType.MainPipe)
                _viewModel.MainPipeStatus = message;
            else
                _viewModel.LateralPipeStatus = message;
        }
    }
}