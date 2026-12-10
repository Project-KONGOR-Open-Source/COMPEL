namespace COMPEL.Endpoints;

/// <summary>
///     Validates the shared bearer token presented to the management interface's endpoints.
///     The token is compared with a fixed-time comparison so a mismatch does not leak the configured token's contents through timing.
/// </summary>
internal static class ManagementInterfaceAuthentication
{
    // The Default, Unconfigured Token In "COMPEL.json"
    // Treated The Same As An Empty Token (Remote Management Disabled) So The Generated Configuration Does Not Enable Management With A Known Placeholder
    private const string PlaceholderToken = "...";

    /// <summary>
    ///     Returns <see langword="null"/> when the request is authorised, or the failing <see cref="IResult"/> otherwise.
    /// </summary>
    public static IResult? Validate(HttpContext httpContext)
    {
        ManagementInterfaceOptions options = httpContext.RequestServices.GetRequiredService<IOptions<ManagementInterfaceOptions>>().Value;

        if (string.IsNullOrEmpty(options.AuthenticationToken) || options.AuthenticationToken == PlaceholderToken)
            return Results.Text("The Management Interface Authentication Token Is Not Configured", statusCode: StatusCodes.Status503ServiceUnavailable);

        if (TryGetBearerToken(httpContext.Request, out string? presentedToken) is false)
            return Results.Unauthorized();

        byte[] expected = Encoding.UTF8.GetBytes(options.AuthenticationToken);
        byte[] presented = Encoding.UTF8.GetBytes(presentedToken);

        return CryptographicOperations.FixedTimeEquals(expected, presented) ? null : Results.Unauthorized();
    }

    private static bool TryGetBearerToken(HttpRequest request, out string presentedToken)
    {
        presentedToken = string.Empty;

        string? header = request.Headers.Authorization;

        if (string.IsNullOrWhiteSpace(header))
            return false;

        const string scheme = "Bearer ";

        if (header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) is false)
            return false;

        presentedToken = header[scheme.Length..].Trim();

        return string.IsNullOrEmpty(presentedToken) is false;
    }
}
