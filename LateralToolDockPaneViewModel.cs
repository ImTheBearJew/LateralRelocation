using ArcGIS.Core.Geometry;
using ArcGIS.Desktop.Editing;
using ArcGIS.Desktop.Framework;
using ArcGIS.Desktop.Framework.Contracts;
using ArcGIS.Desktop.Framework.Threading.Tasks;
using ArcGIS.Desktop.Mapping;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;

namespace LateralRelocation
{
    internal class LateralToolDockPaneViewModel : DockPane
    {
        private const string _dockPaneID = "LateralRelocation_LateralToolDockPane";

        // Pipe data storage
        private Polyline _mainPipeLine = null;
        private Polyline _lateralPipeLine = null;
        private FeatureLayer _mainLayer = null;
        private FeatureLayer _lateralLayer = null;
        private long? _mainOID = null;
        private long? _lateralOID = null;

        protected LateralToolDockPaneViewModel() { }

        public static void Show()
        {
            DockPane pane = FrameworkApplication.DockPaneManager.Find(_dockPaneID);
            pane?.Activate();
        }

        private string _heading = "Lateral Relocation Tool";
        public string Heading
        {
            get => _heading;
            set => SetProperty(ref _heading, value);
        }

        private string _mainPipeStatus = "No main pipe selected";
        public string MainPipeStatus
        {
            get => _mainPipeStatus;
            set => SetProperty(ref _mainPipeStatus, value);
        }

        private string _lateralPipeStatus = "No lateral pipe selected";
        public string LateralPipeStatus
        {
            get => _lateralPipeStatus;
            set => SetProperty(ref _lateralPipeStatus, value);
        }

        private double _distance = 10.0;
        public double Distance
        {
            get => _distance;
            set => SetProperty(ref _distance, value);
        }

        private bool _measureUpstream = true;
        public bool MeasureUpstream
        {
            get => _measureUpstream;
            set => SetProperty(ref _measureUpstream, value);
        }

        private bool _canExecute = false;
        public bool CanExecute
        {
            get => _canExecute;
            set => SetProperty(ref _canExecute, value);
        }

        public ICommand SelectMainPipeCommand => new RelayCommand(() => SelectMainPipe());
        public ICommand SelectLateralPipeCommand => new RelayCommand(() => SelectLateralPipe());
        public ICommand ExecuteCommand => new RelayCommand(() => Execute(), () => CanExecute);

        private async void SelectMainPipe()
        {
            await QueuedTask.Run(() =>
            {
                try
                {
                    var mapView = MapView.Active;
                    if (mapView == null)
                    {
                        MainPipeStatus = "No active map view";
                        return;
                    }

                    var selection = mapView.Map.GetSelection();
                    if (selection.Count == 0)
                    {
                        MainPipeStatus = "Please select a pipe feature in the map first";
                        return;
                    }

                    // Get first selected layer
                    FeatureLayer selectedLayer = null;
                    List<long> selectedOIDs = null;

                    foreach (var kvp in selection.ToDictionary())
                    {
                        if (kvp.Key is FeatureLayer layer && kvp.Value.Count > 0)
                        {
                            selectedLayer = layer;
                            selectedOIDs = kvp.Value;
                            break;
                        }
                    }

                    if (selectedLayer == null || selectedOIDs == null || selectedOIDs.Count == 0)
                    {
                        MainPipeStatus = "No valid feature selected";
                        return;
                    }

                    var selectedOID = selectedOIDs.First();

                    // Get feature geometry
                    using (var featureClass = selectedLayer.GetFeatureClass())
                    using (var cursor = featureClass.Search(new ArcGIS.Core.Data.QueryFilter { ObjectIDs = new List<long> { selectedOID } }))
                    {
                        if (cursor.MoveNext())
                        {
                            var feature = cursor.Current as ArcGIS.Core.Data.Feature;
                            var geometry = feature.GetShape() as Polyline;

                            if (geometry != null)
                            {
                                SetMainPipe(geometry, selectedLayer, selectedOID);
                            }
                            else
                            {
                                MainPipeStatus = "Selected feature is not a line";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    MainPipeStatus = $"Error: {ex.Message}";
                }
            });
        }

        private async void SelectLateralPipe()
        {
            await QueuedTask.Run(() =>
            {
                try
                {
                    var mapView = MapView.Active;
                    if (mapView == null)
                    {
                        LateralPipeStatus = "No active map view";
                        return;
                    }

                    var selection = mapView.Map.GetSelection();
                    if (selection.Count == 0)
                    {
                        LateralPipeStatus = "Please select a pipe feature in the map first";
                        return;
                    }

                    FeatureLayer selectedLayer = null;
                    List<long> selectedOIDs = null;

                    foreach (var kvp in selection.ToDictionary())
                    {
                        if (kvp.Key is FeatureLayer layer && kvp.Value.Count > 0)
                        {
                            selectedLayer = layer;
                            selectedOIDs = kvp.Value;
                            break;
                        }
                    }

                    if (selectedLayer == null || selectedOIDs == null || selectedOIDs.Count == 0)
                    {
                        LateralPipeStatus = "No valid feature selected";
                        return;
                    }

                    var selectedOID = selectedOIDs.First();

                    using (var featureClass = selectedLayer.GetFeatureClass())
                    using (var cursor = featureClass.Search(new ArcGIS.Core.Data.QueryFilter { ObjectIDs = new List<long> { selectedOID } }))
                    {
                        if (cursor.MoveNext())
                        {
                            var feature = cursor.Current as ArcGIS.Core.Data.Feature;
                            var geometry = feature.GetShape() as Polyline;

                            if (geometry != null)
                            {
                                SetLateralPipe(geometry, selectedLayer, selectedOID);
                            }
                            else
                            {
                                LateralPipeStatus = "Selected feature is not a line";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    LateralPipeStatus = $"Error: {ex.Message}";
                }
            });
        }

        public void SetMainPipe(Polyline geometry, FeatureLayer layer, long oid)
        {
            _mainPipeLine = geometry;
            _mainLayer = layer;
            _mainOID = oid;
            MainPipeStatus = $"Main pipe selected (Length: {geometry.Length:F2})";
            UpdateCanExecute();
        }

        public void SetLateralPipe(Polyline geometry, FeatureLayer layer, long oid)
        {
            _lateralPipeLine = geometry;
            _lateralLayer = layer;
            _lateralOID = oid;
            LateralPipeStatus = $"Lateral pipe selected (Length: {geometry.Length:F2})";
            UpdateCanExecute();
        }

        private void UpdateCanExecute()
        {
            CanExecute = _mainPipeLine != null && _lateralPipeLine != null && Distance > 0 && _mainOID.HasValue && _lateralOID.HasValue;
        }

        private async void Execute()
        {
            try
            {
                if (_mainPipeLine == null || _lateralPipeLine == null)
                {
                    ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show("Please select both pipes first.");
                    return;
                }

                await QueuedTask.Run(() =>
                {
                    // Calculate new lateral geometry
                    var newLateralGeometry = GeometryProcessor.RepositionLateral(
                        _mainPipeLine,
                        _lateralPipeLine,
                        Distance,
                        MeasureUpstream);

                    // Create edit operation
                    var editOperation = new EditOperation()
                    {
                        Name = "Reposition Lateral Pipe",
                        SelectNewFeatures = true
                    };

                    // Modify the lateral feature geometry
                    editOperation.Modify(_lateralLayer, _lateralOID.Value, newLateralGeometry);

                    // Don't update attributes for now to avoid field errors
                    // UpdateAttributesIfFieldsExist(editOperation, attributes);

                    // Execute the edit operation
                    if (!editOperation.IsEmpty)
                    {
                        var result = editOperation.Execute();
                        if (result)
                        {
                            ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show(
                                "Lateral pipe successfully repositioned!",
                                "Success");

                            // Clear selections
                            ClearSelections();
                        }
                        else
                        {
                            throw new InvalidOperationException($"Edit failed: {editOperation.ErrorMessage}");
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                ArcGIS.Desktop.Framework.Dialogs.MessageBox.Show(
                    $"Error: {ex.Message}",
                    "Execution Error");
            }
        }

        private void UpdateAttributesIfFieldsExist(EditOperation editOp, Dictionary<string, object> attributes)
        {
            try
            {
                using (var featureClass = _lateralLayer.GetFeatureClass())
                {
                    var definition = featureClass.GetDefinition();
                    var validUpdates = new Dictionary<string, object>();

                    foreach (var kvp in attributes)
                    {
                        // FindField returns -1 if the field does not exist
                        if (definition.FindField(kvp.Key) != -1)
                        {
                            validUpdates[kvp.Key] = kvp.Value;
                        }
                    }

                    if (validUpdates.Count > 0)
                    {
                        editOp.Modify(_lateralLayer, _lateralOID.Value, validUpdates);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Attribute update warning: {ex.Message}");
            }
        }

        private void ClearSelections()
        {
            _mainPipeLine = null;
            _lateralPipeLine = null;
            _mainLayer = null;
            _lateralLayer = null;
            _mainOID = null;
            _lateralOID = null;

            MainPipeStatus = "No main pipe selected";
            LateralPipeStatus = "No lateral pipe selected";
            UpdateCanExecute();
        }
    }

    public class RelayCommand : ICommand
    {
        private readonly System.Action _execute;
        private readonly System.Func<bool> _canExecute;

        public RelayCommand(System.Action execute, System.Func<bool> canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public event System.EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter) => _canExecute?.Invoke() ?? true;
        public void Execute(object parameter) => _execute();
    }
}