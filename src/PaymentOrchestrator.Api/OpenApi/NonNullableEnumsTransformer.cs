using System.Text.Json;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace PaymentOrchestrator.Api.OpenApi;

/// <summary>
/// Removes <c>null</c> from the values of shared enum schemas. A nullable enum property (a routing rule's
/// <c>Currency?</c>) adds it to the shared <c>Currency</c> schema, which would then allow null everywhere,
/// payments included. The nullable property is already described as "null or Currency".
/// </summary>
internal sealed class NonNullableEnumsTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var schema in document.Components?.Schemas?.Values ?? [])
        {
            if (schema is OpenApiSchema { Enum: { Count: > 0 } values })
            {
                foreach (var value in values.Where(value => value is null || value.GetValueKind() == JsonValueKind.Null).ToList())
                {
                    values.Remove(value);
                }
            }
        }

        return Task.CompletedTask;
    }
}
