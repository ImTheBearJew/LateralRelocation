using ArcGIS.Core.Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LateralRelocation
{
    public static class GeometryProcessor
    {
        /// <summary>
        /// Repositions lateral pipe maintaining its original angle relative to the main pipe
        /// </summary>
        public static Polyline RepositionLateral(
            Polyline mainPipe,
            Polyline lateralPipe,
            double distanceAlongMain,
            bool measureUpstream = true)
        {
            if (mainPipe == null)
                throw new ArgumentNullException(nameof(mainPipe));
            if (lateralPipe == null)
                throw new ArgumentNullException(nameof(lateralPipe));

            // Get the start and end points of both pipes
            var mainStart = GetPolylineStartPoint(mainPipe);
            var mainEnd = GetPolylineEndPoint(mainPipe);
            var lateralStart = GetPolylineStartPoint(lateralPipe);
            var lateralEnd = GetPolylineEndPoint(lateralPipe);

            // Determine which end of the lateral connects to the main pipe
            var lateralConnectionInfo = DetermineConnectionEnd(mainPipe, lateralPipe);

            // Calculate the new connection point on the main pipe
            double totalLength = mainPipe.Length;
            double actualDistance = measureUpstream ? distanceAlongMain : (totalLength - distanceAlongMain);

            if (actualDistance < 0 || actualDistance > totalLength)
                throw new ArgumentOutOfRangeException($"Distance must be between 0 and {totalLength:F2}");

            var newConnectionPoint = GeometryEngine.Instance.QueryPoint(
                mainPipe,
                SegmentExtensionType.NoExtension,
                actualDistance,
                AsRatioOrLength.AsLength);

            // Get the main pipe's tangent at both old and new locations
            var originalMainTangent = GetMainPipeTangentAtDistance(mainPipe, lateralConnectionInfo.DistanceAlongMain);
            var newMainTangent = GetMainPipeTangentAtDistance(mainPipe, actualDistance);

            // Create the repositioned lateral based on which end connects
            return CreateRepositionedLateral(
                lateralPipe,
                newConnectionPoint,
                originalMainTangent,
                newMainTangent,
                lateralConnectionInfo);
        }

        private class ConnectionInfo
        {
            public bool IsStartConnected { get; set; }  // true if lateral's start connects to main, false if end connects
            public MapPoint ConnectionPoint { get; set; }
            public double DistanceAlongMain { get; set; }
            public double AngleToMain { get; set; }
        }

        private static ConnectionInfo DetermineConnectionEnd(Polyline mainPipe, Polyline lateralPipe)
        {
            var lateralStart = GetPolylineStartPoint(lateralPipe);
            var lateralEnd = GetPolylineEndPoint(lateralPipe);

            // Find nearest points on main for both ends of lateral
            var nearestToStart = GeometryEngine.Instance.NearestPoint(mainPipe, lateralStart);
            var nearestToEnd = GeometryEngine.Instance.NearestPoint(mainPipe, lateralEnd);

            double distToStart = GeometryEngine.Instance.Distance(lateralStart, nearestToStart.Point);
            double distToEnd = GeometryEngine.Instance.Distance(lateralEnd, nearestToEnd.Point);

            ConnectionInfo info = new ConnectionInfo();

            // Determine which end is closer to the main pipe (that's the connected end)
            if (distToStart <= distToEnd)
            {
                // Start point of lateral connects to main
                info.IsStartConnected = true;
                info.ConnectionPoint = nearestToStart.Point;
                info.DistanceAlongMain = EstimateDistanceAlongPolyline(mainPipe, nearestToStart.Point);

                // Get angle from connection point to next point
                var lateralPoints = GetPolylinePoints(lateralPipe);
                if (lateralPoints.Count >= 2)
                {
                    double dx = lateralPoints[1].X - lateralPoints[0].X;
                    double dy = lateralPoints[1].Y - lateralPoints[0].Y;
                    info.AngleToMain = Math.Atan2(dy, dx);
                }
            }
            else
            {
                // End point of lateral connects to main
                info.IsStartConnected = false;
                info.ConnectionPoint = nearestToEnd.Point;
                info.DistanceAlongMain = EstimateDistanceAlongPolyline(mainPipe, nearestToEnd.Point);

                // Get angle from connection point to previous point
                var lateralPoints = GetPolylinePoints(lateralPipe);
                if (lateralPoints.Count >= 2)
                {
                    int lastIdx = lateralPoints.Count - 1;
                    double dx = lateralPoints[lastIdx - 1].X - lateralPoints[lastIdx].X;
                    double dy = lateralPoints[lastIdx - 1].Y - lateralPoints[lastIdx].Y;
                    info.AngleToMain = Math.Atan2(dy, dx);
                }
            }

            return info;
        }

        private static Polyline CreateRepositionedLateral(
            Polyline originalLateral,
            MapPoint newConnectionPoint,
            (double dx, double dy) originalMainTangent,
            (double dx, double dy) newMainTangent,
            ConnectionInfo connectionInfo)
        {
            try
            {
                // Calculate the original angle relative to main
                double originalMainAngle = Math.Atan2(originalMainTangent.dy, originalMainTangent.dx);
                double relativeAngle = connectionInfo.AngleToMain - originalMainAngle;

                // Normalize to [-PI, PI]
                while (relativeAngle > Math.PI) relativeAngle -= 2 * Math.PI;
                while (relativeAngle < -Math.PI) relativeAngle += 2 * Math.PI;

                // Calculate new angle at new position
                double newMainAngle = Math.Atan2(newMainTangent.dy, newMainTangent.dx);
                double newLateralAngle = newMainAngle + relativeAngle;

                // Get original lateral points
                var originalPoints = GetPolylinePoints(originalLateral);
                var newPoints = new List<MapPoint>();

                if (connectionInfo.IsStartConnected)
                {
                    // Start point connects to main - rebuild from start
                    newPoints.Add(newConnectionPoint);

                    // Calculate rotation difference
                    double originalFirstSegmentAngle = Math.Atan2(
                        originalPoints[1].Y - originalPoints[0].Y,
                        originalPoints[1].X - originalPoints[0].X);
                    double rotationDelta = newLateralAngle - originalFirstSegmentAngle;

                    // Rebuild each segment with rotation applied
                    MapPoint currentPoint = newConnectionPoint;
                    for (int i = 0; i < originalPoints.Count - 1; i++)
                    {
                        double dx = originalPoints[i + 1].X - originalPoints[i].X;
                        double dy = originalPoints[i + 1].Y - originalPoints[i].Y;
                        double segmentLength = Math.Sqrt(dx * dx + dy * dy);
                        double segmentAngle = Math.Atan2(dy, dx);

                        // Apply rotation
                        double newSegmentAngle = segmentAngle + rotationDelta;

                        // Calculate new point
                        double nextX = currentPoint.X + Math.Cos(newSegmentAngle) * segmentLength;
                        double nextY = currentPoint.Y + Math.Sin(newSegmentAngle) * segmentLength;

                        currentPoint = MapPointBuilderEx.CreateMapPoint(nextX, nextY, originalLateral.SpatialReference);
                        newPoints.Add(currentPoint);
                    }
                }
                else
                {
                    // End point connects to main - rebuild from end backwards
                    var reversedOriginal = new List<MapPoint>(originalPoints);
                    reversedOriginal.Reverse();

                    // Start from the connection point (which is the end)
                    newPoints.Add(newConnectionPoint);

                    // Calculate rotation for the last segment (now first in reversed order)
                    double originalLastSegmentAngle = Math.Atan2(
                        reversedOriginal[1].Y - reversedOriginal[0].Y,
                        reversedOriginal[1].X - reversedOriginal[0].X);
                    double rotationDelta = newLateralAngle - originalLastSegmentAngle;

                    // Rebuild each segment with rotation applied
                    MapPoint currentPoint = newConnectionPoint;
                    for (int i = 0; i < reversedOriginal.Count - 1; i++)
                    {
                        double dx = reversedOriginal[i + 1].X - reversedOriginal[i].X;
                        double dy = reversedOriginal[i + 1].Y - reversedOriginal[i].Y;
                        double segmentLength = Math.Sqrt(dx * dx + dy * dy);
                        double segmentAngle = Math.Atan2(dy, dx);

                        // Apply rotation
                        double newSegmentAngle = segmentAngle + rotationDelta;

                        // Calculate new point
                        double nextX = currentPoint.X + Math.Cos(newSegmentAngle) * segmentLength;
                        double nextY = currentPoint.Y + Math.Sin(newSegmentAngle) * segmentLength;

                        currentPoint = MapPointBuilderEx.CreateMapPoint(nextX, nextY, originalLateral.SpatialReference);
                        newPoints.Add(currentPoint);
                    }

                    // Reverse back to original order
                    newPoints.Reverse();
                }

                return PolylineBuilderEx.CreatePolyline(newPoints, originalLateral.SpatialReference);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Error creating repositioned lateral: {ex.Message}", ex);
            }
        }

        private static (double dx, double dy) GetMainPipeTangentAtDistance(Polyline mainPipe, double distance)
        {
            try
            {
                double totalLength = mainPipe.Length;

                // Clamp distance to valid range
                distance = Math.Max(0, Math.Min(totalLength, distance));

                // Use a small offset to calculate the tangent
                double offset = Math.Max(0.1, Math.Min(1.0, totalLength * 0.01));

                double beforeDistance, afterDistance;

                if (distance <= offset)
                {
                    // Near the start
                    beforeDistance = 0;
                    afterDistance = Math.Min(2 * offset, totalLength);
                }
                else if (distance >= totalLength - offset)
                {
                    // Near the end
                    beforeDistance = Math.Max(0, totalLength - 2 * offset);
                    afterDistance = totalLength;
                }
                else
                {
                    // In the middle
                    beforeDistance = distance - offset;
                    afterDistance = distance + offset;
                }

                // Get points at these distances
                var beforePoint = GeometryEngine.Instance.QueryPoint(
                    mainPipe,
                    SegmentExtensionType.NoExtension,
                    beforeDistance,
                    AsRatioOrLength.AsLength);

                var afterPoint = GeometryEngine.Instance.QueryPoint(
                    mainPipe,
                    SegmentExtensionType.NoExtension,
                    afterDistance,
                    AsRatioOrLength.AsLength);

                // Calculate tangent vector
                double dx = afterPoint.X - beforePoint.X;
                double dy = afterPoint.Y - beforePoint.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);

                if (length > 0.0001)
                {
                    // Normalize
                    return (dx / length, dy / length);
                }

                // Fallback if we somehow get the same point
                return (1.0, 0.0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error getting tangent: {ex.Message}");
                return (1.0, 0.0);
            }
        }

        private static double EstimateDistanceAlongPolyline(Polyline polyline, MapPoint targetPoint)
        {
            try
            {
                // More efficient method using binary search
                double totalLength = polyline.Length;
                double left = 0;
                double right = totalLength;
                double epsilon = 0.001; // Precision threshold

                while (right - left > epsilon)
                {
                    double mid1 = left + (right - left) / 3;
                    double mid2 = right - (right - left) / 3;

                    var point1 = GeometryEngine.Instance.QueryPoint(
                        polyline, SegmentExtensionType.NoExtension, mid1, AsRatioOrLength.AsLength);
                    var point2 = GeometryEngine.Instance.QueryPoint(
                        polyline, SegmentExtensionType.NoExtension, mid2, AsRatioOrLength.AsLength);

                    double dist1 = GeometryEngine.Instance.Distance(point1, targetPoint);
                    double dist2 = GeometryEngine.Instance.Distance(point2, targetPoint);

                    if (dist1 > dist2)
                    {
                        left = mid1;
                    }
                    else
                    {
                        right = mid2;
                    }
                }

                return (left + right) / 2;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error estimating distance: {ex.Message}");
                return polyline.Length * 0.5;
            }
        }

        // Helper methods
        private static List<MapPoint> GetPolylinePoints(Polyline polyline)
        {
            var points = new List<MapPoint>();
            for (int i = 0; i < polyline.PointCount; i++)
            {
                var point = polyline.Points[i];
                points.Add(MapPointBuilderEx.CreateMapPoint(point.X, point.Y, polyline.SpatialReference));
            }
            return points;
        }

        private static MapPoint GetPolylineStartPoint(Polyline polyline)
        {
            var points = GetPolylinePoints(polyline);
            return points.FirstOrDefault() ?? throw new InvalidOperationException("Polyline has no points");
        }

        private static MapPoint GetPolylineEndPoint(Polyline polyline)
        {
            var points = GetPolylinePoints(polyline);
            return points.LastOrDefault() ?? throw new InvalidOperationException("Polyline has no points");
        }
    }
}