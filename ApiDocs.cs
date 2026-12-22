using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed record ConfigResponse(
    int max_resolution,
    float face_confidence,
    float plate_confidence,
    long max_upload_bytes,
    bool faces,
    bool plates);

sealed record HealthResponse(
    string status,
    bool face_model_present,
    bool plate_model_present);

sealed class ApiDocsFilter(Settings settings) : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        switch (context.ApiDescription.RelativePath?.Trim('/'))
        {
            case "blur":
                ConfigureBlur(operation);
                break;
            case "config":
                operation.Summary = "Get web UI defaults";
                operation.Description = "Returns the server’s default resolution, confidence thresholds, upload limit and enabled targets.";
                break;
            case "health":
                operation.Summary = "Check server readiness";
                operation.Description = "Confirms the API is running and both detection models are present.";
                break;
        }
    }

    private void ConfigureBlur(OpenApiOperation operation)
    {
        operation.Summary = "Anonymize an image";
        operation.Description =
            "Detects and masks faces and/or registration plates, then returns a PNG. " +
            "Example: `POST /blur?faces=true&plates=true&mode=solid&face_confidence=0.7&plate_confidence=0.5&max_resolution=1440`";

        var parameters = (operation.Parameters ?? [])
            .OfType<OpenApiParameter>()
            .ToDictionary(parameter => parameter.Name!, StringComparer.OrdinalIgnoreCase);

        ConfigureMode(parameters.GetValueOrDefault("mode"));
        ConfigureConfidence(parameters.GetValueOrDefault("face_confidence"), "face", settings.FaceConfidence);
        ConfigureConfidence(parameters.GetValueOrDefault("plate_confidence"), "plate", settings.PlateConfidence);
        if (parameters.GetValueOrDefault("plate_confidence") is { } plateConfidence)
        {
            plateConfidence.Description += " The plate model uses this value divided by 10.";
        }

        if (parameters.GetValueOrDefault("faces") is { } faces)
        {
            faces.Description = "Detect and mask faces.";
            faces.Example = JsonValue.Create(true);
        }

        if (parameters.GetValueOrDefault("plates") is { } plates)
        {
            plates.Description = "Detect and mask registration plates.";
            plates.Example = JsonValue.Create(true);
        }

        if (parameters.GetValueOrDefault("max_resolution") is { } maxResolution)
        {
            maxResolution.Description =
                $"Maximum output size (0–8192). 0 keeps the original dimensions. Default: {settings.MaxResolution}.";
            maxResolution.Example = JsonValue.Create(settings.MaxResolution);
            SetConstraints(maxResolution, 0, 8192);
        }

        if (operation.RequestBody is OpenApiRequestBody requestBody)
        {
            requestBody.Description =
                $"Image file (JPEG, PNG or WebP). Maximum {settings.MaxUploadMiB} MiB and 24 megapixels.";
            requestBody.Required = true;
        }

        operation.Responses ??= new OpenApiResponses();
        operation.Responses["200"] = new OpenApiResponse
        {
            Description = "PNG image with the selected regions masked.",
            Headers = new Dictionary<string, IOpenApiHeader>
            {
                ["X-Faces-Detected"] = Header("Number of faces masked.", "2"),
                ["X-Plates-Detected"] = Header("Number of registration plates masked.", "1"),
                ["X-Output-Width"] = Header("Output image width in pixels.", "2560"),
                ["X-Output-Height"] = Header("Output image height in pixels.", "1440")
            }
        };
        AddError(operation.Responses, "400", "Invalid image, unsupported format or more than 24 megapixels.",
            "Unsupported image or exceeds 24 megapixels");
        AddError(operation.Responses, "413", "Upload exceeds the configured size limit.", "Upload too large");
        AddError(operation.Responses, "422", "Invalid detection options.", "Invalid detection options");
        AddError(operation.Responses, "503", "Processing failed or a detector is unavailable.", "Image processing failed");
    }

    private static void ConfigureMode(OpenApiParameter? parameter)
    {
        if (parameter is null)
        {
            return;
        }

        parameter.Description = "Masking method.";
        parameter.Example = JsonValue.Create("solid");

        if (parameter.Schema is OpenApiSchema schema)
        {
            schema.Description = "How detected regions are hidden.";
            schema.Enum = [JsonValue.Create("blur"), JsonValue.Create("pixelate"), JsonValue.Create("solid")];
            schema.Default = JsonValue.Create("blur");
        }
    }

    private static void ConfigureConfidence(OpenApiParameter? parameter, string target, float defaultConfidence)
    {
        if (parameter is null)
        {
            return;
        }

        parameter.Description = $"Confidence threshold for {target} detection (0.1–1). Default: {defaultConfidence}.";
        parameter.Example = JsonValue.Create(defaultConfidence);
        SetConstraints(parameter, 0.1m, 1m);

        if (parameter.Schema is OpenApiSchema schema)
        {
            schema.Description = parameter.Description;
        }
    }

    private static void SetConstraints(OpenApiParameter parameter, decimal minimum, decimal maximum)
    {
        if (parameter.Schema is not OpenApiSchema schema)
        {
            return;
        }

        schema.Minimum = minimum.ToString(System.Globalization.CultureInfo.InvariantCulture);
        schema.Maximum = maximum.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static OpenApiHeader Header(string description, string example) => new()
    {
        Description = description,
        Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
        Example = JsonValue.Create(example)
    };

    private static void AddError(OpenApiResponses responses, string status, string description, string detail)
    {
        responses[status] = new OpenApiResponse
        {
            Description = description,
            Content = new Dictionary<string, IOpenApiMediaType>
            {
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Properties = new Dictionary<string, IOpenApiSchema>
                        {
                            ["detail"] = new OpenApiSchema { Type = JsonSchemaType.String }
                        }
                    },
                    Example = JsonSerializer.SerializeToNode(new { detail })
                }
            }
        };
    }
}
