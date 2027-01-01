using System.Text.Json;
using System.Text.Json.Serialization;
using SysPulseMonitor.Models;

namespace SysPulseMonitor.Services;

// Missing or invalid numeric observations never become 0 or a string masquerading as a number.
internal static class TelemetryValues
{
    internal static float? Finite(float? value) => value.HasValue && float.IsFinite(value.Value) ? value : null;
    internal static double? Finite(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;

    private static readonly JsonSerializerOptions ReportOptions = CreateReportOptions();

    private static JsonSerializerOptions CreateReportOptions()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        options.Converters.Add(new FiniteSingleConverter());
        options.Converters.Add(new FiniteDoubleConverter());
        return options;
    }

    internal static string SerializeReport(HardwareSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, ReportOptions);

    private sealed class FiniteSingleConverter : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetSingle();
        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
        {
            if (float.IsFinite(value)) writer.WriteNumberValue(value);
            else writer.WriteNullValue();
        }
    }

    private sealed class FiniteDoubleConverter : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetDouble();
        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            if (double.IsFinite(value)) writer.WriteNumberValue(value);
            else writer.WriteNullValue();
        }
    }
}
