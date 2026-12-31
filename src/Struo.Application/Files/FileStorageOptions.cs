using Struo.Application.Configuration;

namespace Struo.Application.Files;

public sealed class FileStorageOptions
{
    public const string SectionName = "Struo:Files";

    /// <summary>What the multipart framing adds around the file bytes of an upload request body, in
    /// bytes. A request with one file part, a 255-character file name and a <c>folderId</c> part
    /// measured 588 bytes of framing; 64 KiB leaves room for further parts and headers a client adds.
    /// The request-body cap of the upload endpoints is <see cref="MaxUploadBytes"/> plus this.</summary>
    public const long UploadFramingHeadroomBytes = 64 * 1024;

    /// <summary>The largest accepted <see cref="MaxUploadBytes"/>: adding the framing headroom to it
    /// cannot overflow.</summary>
    public const long MaxUploadBytesCeiling = long.MaxValue - UploadFramingHeadroomBytes;

    public string Backend { get; set; } = "local";          // "local" | "s3" | "custom"
    public long MaxUploadBytes { get; set; } = 26_214_400;   // 25 MB
    public string[] AllowedContentTypes { get; set; } = [];  // empty = allow all

    // When true, GET /api/files/{id}/content 302-redirects to a storage presigned URL (offloads
    // bytes to S3/CDN). Default false: the API streams the bytes itself, which keeps the storage
    // endpoint private and works when the browser cannot reach storage (or its scheme) directly.
    public bool PresignedRedirect { get; set; } = false;

    /// <summary>Status given to a newly uploaded file: <c>published</c> (readable by anyone with its
    /// id) or <c>draft</c> (readable only by callers with a file write grant).</summary>
    public string DefaultStatus { get; set; } = PublishedStatus;

    public const string PublishedStatus = "published";
    public const string DraftStatus = "draft";

    public LocalOptions Local { get; set; } = new();
    public S3Options S3 { get; set; } = new();
    public ImageTransformOptions ImageTransform { get; set; } = new();

    public sealed class LocalOptions
    {
        /// <summary>Directory of the local backend. A relative path resolves against the content root, an absolute one is used as given.</summary>
        public string RootPath { get; set; } = "App_Data/uploads";
    }

    public sealed class S3Options
    {
        public string? Endpoint { get; set; }
        public string? Bucket { get; set; }
        public string? AccessKey { get; set; }
        public string? SecretKey { get; set; }
        public string Region { get; set; } = "us-east-1";
        public bool ForcePathStyle { get; set; } = true;
        public int PresignTtlSeconds { get; set; } = 300;

        /// <summary><see cref="ChecksumWhenRequired"/> adds a checksum to a request, and checks one on
        /// a response, only where the operation demands it. <see cref="ChecksumWhenSupported"/> does so
        /// for every operation that supports it, which some S3-compatible services reject.</summary>
        public string ChecksumMode { get; set; } = ChecksumWhenRequired;

        /// <summary>True signs an upload as an <c>aws-chunked</c> stream (a signature per chunk). False
        /// signs it with the SHA-256 of the whole payload and sends no chunk framing, for an
        /// S3-compatible service that rejects chunked uploads. Independent of
        /// <see cref="ChecksumMode"/>, which only governs checksums.</summary>
        public bool UseChunkEncoding { get; set; } = true;

        /// <summary>The longest lifetime S3 accepts for a presigned URL (SigV4), in seconds.</summary>
        public const int MaxPresignTtlSeconds = 604_800;

        internal void Validate()
        {
            var fields = new[]
            {
                (Name: nameof(Endpoint), Value: Endpoint), (Name: nameof(Bucket), Value: Bucket),
                (Name: nameof(AccessKey), Value: AccessKey), (Name: nameof(SecretKey), Value: SecretKey)
            };
            foreach (var (name, value) in fields)
            {
                var key = $"{SectionPrefix}:{name}";
                if (string.IsNullOrWhiteSpace(value))
                    throw new InvalidOperationException(
                        $"{key} is required when Backend=s3; set it, for example with the environment variable {ConfigurationPlaceholders.EnvironmentVariable(key)}.");
                if (ConfigurationPlaceholders.IsPlaceholder(value))
                    throw new InvalidOperationException(
                        $"{key} is still the shipped placeholder {ConfigurationPlaceholders.Value}; set a real value, for example with the environment variable {ConfigurationPlaceholders.EnvironmentVariable(key)}.");
            }
            ValidateEndpoint();
            ValidatePresignTtl();
        }

        // The client takes the value as written and picks http or https from its first characters, so
        // surrounding whitespace is refused rather than trimmed. A message never echoes the value, which
        // may carry credentials.
        private void ValidateEndpoint()
        {
            var key = $"{SectionPrefix}:{nameof(Endpoint)}";
            var env = ConfigurationPlaceholders.EnvironmentVariable(key);
            var value = Endpoint!;
            if (value != value.Trim())
                throw new InvalidOperationException(
                    $"{key} has leading or trailing whitespace; remove it, for example in the environment variable {env}.");
            if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("http" or "https"))
                throw new InvalidOperationException(
                    $"{key} must be an absolute http or https URI such as https://s3.example.com; set it, for example with the environment variable {env}.");
            if (endpoint.UserInfo.Length > 0)
                throw new InvalidOperationException(
                    $"{key} must not carry a user name or password (set it with the environment variable {env} without them); the credentials belong in {SectionPrefix}:{nameof(AccessKey)} and {SectionPrefix}:{nameof(SecretKey)}.");
        }

        internal void ValidatePresignTtl()
        {
            if (PresignTtlSeconds is < 1 or > MaxPresignTtlSeconds)
                throw new InvalidOperationException(
                    $"{SectionPrefix}:{nameof(PresignTtlSeconds)} ({PresignTtlSeconds}) must be between 1 and {MaxPresignTtlSeconds} seconds; set it, for example with the environment variable {ConfigurationPlaceholders.EnvironmentVariable($"{SectionPrefix}:{nameof(PresignTtlSeconds)}")}.");
        }

        private const string SectionPrefix = SectionName + ":S3";

        public const string ChecksumWhenRequired = "WhenRequired";
        public const string ChecksumWhenSupported = "WhenSupported";
    }

    public sealed class ImageTransformOptions
    {
        public bool Enabled { get; set; } = true;
        public int MaxWidth { get; set; } = 4096;
        public int MaxHeight { get; set; } = 4096;

        /// <summary>The formats applied by <see cref="ApplyCollectionDefaults"/> when none are
        /// configured. Held as a named default rather than a property initializer because
        /// ConfigurationBinder APPENDS bound array elements to a non-empty collection default instead
        /// of replacing it, which made narrowing this list impossible.</summary>
        public static readonly string[] DefaultAllowedFormats = ["webp", "jpeg", "png", "avif"];

        /// <summary>Empty until <see cref="ApplyCollectionDefaults"/> runs. <c>AddStruoFiles</c>
        /// registers that as a <c>PostConfigure</c>; a caller constructing this type directly (rather
        /// than through DI) must call it itself, or <c>FilesController</c> will reject every explicitly
        /// requested <c>format</c> — an empty list means no format ever matches the allow-check.</summary>
        public string[] AllowedFormats { get; set; } = [];
        public int DefaultQuality { get; set; } = 82;

        // Root directory for cached transformed-image variants (IImageVariantCache). A relative path
        // resolves against the content root (IHostEnvironment.ContentRootPath) at DI registration
        // time, never the process working directory; an absolute path is used as given.
        public string CachePath { get; set; } = "App_Data/image-cache";

        public static readonly int[] DefaultSizeSteps =
            [64, 128, 256, 320, 480, 640, 768, 1024, 1280, 1600, 1920, 2560, 3840, 4096];

        public static readonly string[] DefaultTransformableContentTypes =
            ["image/jpeg", "image/png", "image/webp", "image/avif", "image/gif"];

        /// <summary>Output sizes a requested width/height snaps UP to; above the last step the last
        /// step applies. Empty until <see cref="ApplyCollectionDefaults"/> runs.</summary>
        public int[] SizeSteps { get; set; } = [];

        /// <summary>Source content types that are transformed; any other image (e.g. SVG) is served
        /// as the original bytes. Empty until <see cref="ApplyCollectionDefaults"/> runs.</summary>
        public string[] TransformableContentTypes { get; set; } = [];

        /// <summary>Transforms that may run at the same time across all requests, at least 2.
        /// Anonymous requests may hold at most one slot fewer, so an authenticated request can
        /// always use the remaining slot.</summary>
        public int MaxConcurrentTransforms { get; set; } = 2;

        /// <summary>Seconds a request waits for a free transform slot before answering 503.</summary>
        public int QueueTimeoutSeconds { get; set; } = 10;

        /// <summary>Disk cache size cap in bytes; least-recently-used variants are evicted above it.
        /// 0 or less = no cap.</summary>
        public long CacheMaxBytes { get; set; } = 2_147_483_648;

        /// <summary>Largest source (width x height) that is decoded; a larger source is served as the
        /// original bytes.</summary>
        public long MaxSourcePixels { get; set; } = 50_000_000;

        /// <summary>Applies defaults that cannot live in a property initializer without
        /// ConfigurationBinder appending to them. Must run after binding and before the value is
        /// consumed.</summary>
        public void ApplyCollectionDefaults()
        {
            if (AllowedFormats.Length == 0) AllowedFormats = [.. DefaultAllowedFormats];
            if (SizeSteps.Length == 0) SizeSteps = [.. DefaultSizeSteps];
            if (TransformableContentTypes.Length == 0)
                TransformableContentTypes = [.. DefaultTransformableContentTypes];
        }

        public void Validate()
        {
            if (MaxWidth < 1)
                throw new InvalidOperationException("Struo:Files:ImageTransform:MaxWidth must be at least 1.");
            if (ContentRootPaths.IsDriveRelative(CachePath))
                throw new InvalidOperationException(
                    ContentRootPaths.DriveRelativeMessage("Struo:Files:ImageTransform:CachePath", CachePath));
            if (MaxHeight < 1)
                throw new InvalidOperationException("Struo:Files:ImageTransform:MaxHeight must be at least 1.");
            if (DefaultQuality is < 1 or > 100)
                throw new InvalidOperationException("Struo:Files:ImageTransform:DefaultQuality must be between 1 and 100.");
            if (SizeSteps.Any(s => s < 1))
                throw new InvalidOperationException("Struo:Files:ImageTransform:SizeSteps entries must be positive.");
            if (MaxConcurrentTransforms < 2)
                throw new InvalidOperationException("Struo:Files:ImageTransform:MaxConcurrentTransforms must be at least 2.");
            if (QueueTimeoutSeconds < 0)
                throw new InvalidOperationException("Struo:Files:ImageTransform:QueueTimeoutSeconds must not be negative.");
            if (MaxSourcePixels < 1)
                throw new InvalidOperationException("Struo:Files:ImageTransform:MaxSourcePixels must be positive.");
        }
    }

    /// <summary>Applies defaults that cannot live in a property initializer without
    /// ConfigurationBinder appending to them. Must run after binding and before the value is
    /// consumed; <c>FileStorageServiceCollectionExtensions.AddStruoFiles</c> registers this as a
    /// <c>PostConfigure</c> callback.</summary>
    public void ApplyCollectionDefaults() => ImageTransform.ApplyCollectionDefaults();

    // Uploads are compared as bare media types, so an entry with parameters, a wildcard or stray blanks
    // can never match; it would silently allow no upload, while the other entries still apply.
    private void RequireBareContentTypes()
    {
        const string Key = "Struo:Files:AllowedContentTypes (environment variable Struo__Files__AllowedContentTypes__<index>)";
        foreach (var entry in AllowedContentTypes)
        {
            if (!DeclaredContentType.TryNormalize(entry, out var bare))
                throw new InvalidOperationException(
                    $"{Key} entry '{entry}' is not a media type such as 'image/png'; wildcards and lists are not supported.");
            if (!string.Equals(entry, bare, StringComparison.OrdinalIgnoreCase))
            {
                var reason = entry.Contains(';') ? "this entry has parameters" : "this entry has surrounding blanks";
                throw new InvalidOperationException(
                    $"{Key} entry '{entry}' can never match an upload, because uploaded content types are compared as bare media types and {reason}. Use '{bare}'.");
            }
        }
    }

    public void Validate()
    {
        ImageTransform.Validate();
        if (MaxUploadBytes is < 1 or > MaxUploadBytesCeiling)
            throw new InvalidOperationException(
                $"Struo:Files:MaxUploadBytes must be between 1 and {MaxUploadBytesCeiling} (got {MaxUploadBytes}).");
        RequireBareContentTypes();
        if (DefaultStatus is not (PublishedStatus or DraftStatus))
            throw new InvalidOperationException(
                $"Unknown Struo:Files:DefaultStatus '{DefaultStatus}' (expected '{PublishedStatus}' or '{DraftStatus}').");
        switch (Backend?.ToLowerInvariant())
        {
            case "local":
                if (string.IsNullOrWhiteSpace(Local.RootPath))
                    throw new InvalidOperationException("Struo:Files:Local:RootPath is required when Backend=local.");
                if (ContentRootPaths.IsDriveRelative(Local.RootPath))
                    throw new InvalidOperationException(
                        ContentRootPaths.DriveRelativeMessage("Struo:Files:Local:RootPath", Local.RootPath));
                break;
            case "s3":
                S3.Validate();
                if (S3.ChecksumMode is not (S3Options.ChecksumWhenRequired or S3Options.ChecksumWhenSupported))
                    throw new InvalidOperationException(
                        $"Unknown Struo:Files:S3:ChecksumMode '{S3.ChecksumMode}' (expected '{S3Options.ChecksumWhenRequired}' or '{S3Options.ChecksumWhenSupported}').");
                break;
            case "custom":
                // The fork registers its own IFileStorage; only the presign lifetime it may use is checked.
                S3.ValidatePresignTtl();
                break;
            default:
                throw new InvalidOperationException($"Unknown Struo:Files:Backend '{Backend}' (expected 'local', 's3' or 'custom').");
        }
    }
}
