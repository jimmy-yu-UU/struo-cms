// src/Struo.Application/Configuration/GraphQlOptions.cs
namespace Struo.Application.Configuration;

/// <summary>
/// GraphQL settings under <c>GraphQl:*</c>. The depth, cost, field-repetition and batch-size limits are read from
/// configuration once, while services are registered (the HotChocolate rules take plain values), and a value
/// outside its range fails startup. Code that configures this options type, for example
/// <c>services.Configure&lt;GraphQlOptions&gt;(...)</c>, has no effect on them: set them in configuration.
/// </summary>
public sealed class GraphQlOptions
{
    public const string SectionName = "GraphQl";

    /// <summary>
    /// Whether this instance may disclose its GraphQL schema. Governs BOTH routes that can read it:
    /// introspection queries (<c>__schema</c>/<c>__type</c>) and HotChocolate's built-in
    /// <c>GET /graphql?sdl</c>. They are one concern: gating only introspection while leaving
    /// <c>?sdl</c> open would still serve the complete SDL to an anonymous caller in Production, even
    /// though a reader might reasonably assume introspection-off is enough.
    /// <para>
    /// <c>null</c> (the default) means "Development only", which preserves the shipped behavior. Set it
    /// explicitly to override per environment without a rebuild — <c>GraphQl__ExposeSchema=true</c> is
    /// the intended switch for a fork that deliberately publishes a public GraphQL API and wants its
    /// schema readable in Production.
    /// </para>
    /// <para>
    /// This is schema DISCLOSURE only. Query execution through <c>POST /graphql</c> is unaffected in
    /// either setting: a client that already knows its queries never reads the schema at runtime, so
    /// closing this does not break any GraphQL consumer. What it does affect is schema-dependent
    /// TOOLING — codegen, Postman/Insomnia schema import, Apollo Sandbox — which should point at a
    /// Development or staging instance. The Nitro browser IDE is gated separately (and stays
    /// Development-only regardless of this setting): shipping a browser IDE is a much larger decision
    /// than exposing SDL text.
    /// </para>
    /// </summary>
    public bool? ExposeSchema { get; set; }

    /// <summary>Deepest selection nesting an operation may have; introspection fields are exempt. Must be greater than 0.</summary>
    public int MaxExecutionDepth { get; set; } = 12;

    /// <summary>Highest static field cost one operation may accrue. Must be greater than 0.</summary>
    public double MaxFieldCost { get; set; } = 150;

    /// <summary>Highest static type cost one operation may accrue. Must be greater than 0.</summary>
    public double MaxTypeCost { get; set; } = 150;

    /// <summary>How many times one field (a type and a field name) may appear along one path of an operation. Must be between 1 and 65535.</summary>
    public int MaxFieldCycleDepth { get; set; } = 3;

    /// <summary>The longest variable batch one request may carry: how many variable sets a single operation may be run with. Must be between 1 and 1024: 1024 is HotChocolate's own default and this range is this template's choice.</summary>
    public int MaxBatchSize { get; set; } = DefaultMaxBatchSize;

    /// <summary>The shipped value of <see cref="MaxBatchSize"/>.</summary>
    public const int DefaultMaxBatchSize = 50;

    /// <summary>The largest accepted <see cref="MaxBatchSize"/>, equal to HotChocolate's default.</summary>
    public const int MaxBatchSizeCeiling = 1024;
}
