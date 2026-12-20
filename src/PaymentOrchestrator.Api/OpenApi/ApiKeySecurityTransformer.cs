using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using PaymentOrchestrator.Api.Authentication;

namespace PaymentOrchestrator.Api.OpenApi;

/// <summary>
/// Describes the credentials in the OpenAPI document, so Scalar asks for them: the API key in
/// <c>X-Api-Key</c>, or a panel token in <c>Authorization: Bearer</c>. Every operation requires one of
/// them, except those marked <c>[AllowAnonymous]</c>.
/// </summary>
internal sealed class ApiKeySecurityTransformer : IOpenApiDocumentTransformer, IOpenApiOperationTransformer
{
    public const string PanelTokenSchemeName = "PanelToken";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[ApiKeyAuthentication.SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = ApiKeyAuthentication.HeaderName,
            Description = "The merchant's API key, returned once by POST /api/v1/merchants or POST /api/v1/auth/sign-up.",
        };
        document.Components.SecuritySchemes[PanelTokenSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "A panel user's access token, from POST /api/v1/auth/token (D-037).",
        };

        return Task.CompletedTask;
    }

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
        {
            return Task.CompletedTask;
        }

        // Two requirements: either one is enough.
        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(ApiKeyAuthentication.SchemeName, context.Document)] = [],
        });
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(PanelTokenSchemeName, context.Document)] = [],
        });

        return Task.CompletedTask;
    }
}
