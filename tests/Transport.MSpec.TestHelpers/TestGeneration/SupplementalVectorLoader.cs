using System.Text.Json;

namespace Transport.MSpec.TestHelpers.TestGeneration
{

    public static class SupplementalVectorLoader
    {
        public static List<TestVector> LoadFromJson(string jsonContent)
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };

            List<SupplementalVector>? supplementals = JsonSerializer.Deserialize<List<SupplementalVector>>(jsonContent, options);
            if (supplementals is null)
            {
                return [];
            }

            return supplementals.Select(ConvertToTestVector).ToList();
        }

        public static List<TestVector> LoadFromFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                return [];
            }

            string json = File.ReadAllText(filePath);
            return LoadFromJson(json);
        }

        private static TestVector ConvertToTestVector(SupplementalVector sv)
        {
            byte[] rawBytes = sv.HexBytes
                .Select(h => Convert.ToByte(h, 16))
                .ToArray();

            Dictionary<string, object?> expectedValues = new Dictionary<string, object?>();
            foreach (KeyValuePair<string, object> kvp in sv.ExpectedFields)
            {
                expectedValues[kvp.Key] = ConvertJsonElement(kvp.Value);
            }

            TransportType transport = sv.Transport.ToLowerInvariant() switch
            {
                "rtu" => TransportType.Rtu,
                "ascii" => TransportType.Ascii,
                _ => TransportType.Tcp
            };

            ProtocolRequest? request = null;
            if (sv.Request is not null)
            {
                request = new ProtocolRequest
                {
                    FunctionCode = sv.Request.FunctionCode,
                    SlaveAddress = sv.Request.SlaveAddress,
                    StartAddress = sv.Request.StartAddress,
                    Quantity = sv.Request.Quantity,
                    Extensions = sv.Request.Extensions
                };

                if (sv.Request.WriteData is not null)
                {
                    request.WriteData = sv.Request.WriteData
                        .Select(h => Convert.ToByte(h, 16))
                        .ToArray();
                }
            }

            return new TestVector
            {
                CaseName = sv.CaseName,
                FunctionCode = sv.FunctionCode,
                IsResponse = sv.IsResponse,
                IsError = sv.IsError,
                ExpectedValues = expectedValues,
                RawBytes = rawBytes,
                Description = sv.Description,
                Transport = transport,
                Request = request
            };
        }

        private static object? ConvertJsonElement(object? value)
        {
            if (value is JsonElement element)
            {
                return element.ValueKind switch
                {
                    JsonValueKind.Number => element.TryGetInt64(out long l) ? l : element.GetDouble(),
                    JsonValueKind.String => element.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Null => null,
                    _ => element.ToString()
                };
            }

            return value;
        }
    }
}
