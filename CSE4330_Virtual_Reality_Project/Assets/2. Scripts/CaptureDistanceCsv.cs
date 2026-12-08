using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

internal static class CaptureDistanceCsv
{
    internal static string Measure(Transform eye, Transform target)
    {
        float distance = Vector3.Distance(eye.position, target.position);
        return distance.ToString("F3", CultureInfo.InvariantCulture);
    }

    internal static void AppendTrial(
        string runFolder, string[] headers, string[] values, (string Column, string Value)[] distances)
    {
        string path = Path.Combine(runFolder, "results.csv");

        if (!File.Exists(path))
            File.WriteAllText(path, string.Join(",", headers.Concat(distances.Select(entry => entry.Column))) +
                System.Environment.NewLine);

        File.AppendAllText(path, string.Join(",", values.Concat(distances.Select(entry => entry.Value))
            .Select(value => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"")) +
            System.Environment.NewLine);
    }

    internal static void Append(
        string runFolder, int caseIndex, float angle, string imagePath,
        params (string Column, string Value)[] measurements)
    {
        string path = Path.Combine(runFolder, "distances.csv");

        if (!File.Exists(path))
        {
            File.WriteAllText(path,
                "case_index,angle_deg," + string.Join(",", measurements.Select(entry => entry.Column)) +
                ",image_file" + System.Environment.NewLine);
        }

        string values = string.Join(",", measurements.Select(entry => entry.Value));
        string quotedImagePath = "\"" + imagePath.Replace("\"", "\"\"") + "\"";
        string row = System.FormattableString.Invariant(
            $"{caseIndex},{angle:F3},{values},{quotedImagePath}");
        File.AppendAllText(path, row + System.Environment.NewLine);
    }
}
