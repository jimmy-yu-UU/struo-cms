using AwesomeAssertions;
using Struo.Application.Files;
using Xunit;

namespace Struo.Tests.Files;

public class FileStorageOptionsTests
{
    [Fact]
    public void Local_backend_requires_root_path()
    {
        var o = new FileStorageOptions { Backend = "local", Local = new() { RootPath = "" } };
        o.Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>();
    }

    private static FileStorageOptions.S3Options CompleteS3() =>
        new() { Endpoint = "http://x", Bucket = "b", AccessKey = "k", SecretKey = "s" };

    [Fact]
    public void S3_backend_with_every_connection_field_passes() =>
        new FileStorageOptions { Backend = "s3", S3 = CompleteS3() }
            .Invoking(x => x.Validate()).Should().NotThrow();

    [Theory]
    [InlineData(nameof(FileStorageOptions.S3Options.Endpoint))]
    [InlineData(nameof(FileStorageOptions.S3Options.Bucket))]
    [InlineData(nameof(FileStorageOptions.S3Options.AccessKey))]
    [InlineData(nameof(FileStorageOptions.S3Options.SecretKey))]
    public void S3_backend_requires_each_connection_field(string blankField)
    {
        var s3 = CompleteS3();
        typeof(FileStorageOptions.S3Options).GetProperty(blankField)!.SetValue(s3, null);

        new FileStorageOptions { Backend = "s3", S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Struo:Files:S3*");
    }

    [Theory]
    [InlineData(nameof(FileStorageOptions.S3Options.Endpoint), "Struo__Files__S3__Endpoint")]
    [InlineData(nameof(FileStorageOptions.S3Options.Bucket), "Struo__Files__S3__Bucket")]
    [InlineData(nameof(FileStorageOptions.S3Options.AccessKey), "Struo__Files__S3__AccessKey")]
    [InlineData(nameof(FileStorageOptions.S3Options.SecretKey), "Struo__Files__S3__SecretKey")]
    public void S3_backend_rejects_the_shipped_placeholder_naming_the_key_and_its_env_var(string field, string envVar)
    {
        var s3 = CompleteS3();
        typeof(FileStorageOptions.S3Options).GetProperty(field)!.SetValue(s3, "REPLACE_ME");

        new FileStorageOptions { Backend = "s3", S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage($"*Struo:Files:S3:{field}*REPLACE_ME*{envVar}*");
    }

    [Theory]
    [InlineData("replace_me")]
    [InlineData("  Replace_Me  ")]
    public void The_placeholder_is_matched_case_insensitively_and_trimmed(string value) =>
        new FileStorageOptions { Backend = "s3", S3 = new() { Endpoint = "http://x", Bucket = value, AccessKey = "k", SecretKey = "s" } }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Struo:Files:S3:Bucket*");

    [Fact]
    public void The_shipped_placeholders_start_when_the_backend_is_local() =>
        new FileStorageOptions
        {
            Backend = "local",
            S3 = new() { Endpoint = "REPLACE_ME", Bucket = "REPLACE_ME", AccessKey = "REPLACE_ME", SecretKey = "REPLACE_ME" },
        }.Invoking(x => x.Validate()).Should().NotThrow();

    [Theory]
    [InlineData("localhost:9000")]
    [InlineData("/relative")]
    [InlineData("ftp://storage.example.com")]
    [InlineData("minio")]
    public void S3_endpoint_must_be_an_absolute_http_or_https_uri(string endpoint)
    {
        var s3 = CompleteS3();
        s3.Endpoint = endpoint;

        new FileStorageOptions { Backend = "s3", S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Struo:Files:S3:Endpoint*absolute http or https*Struo__Files__S3__Endpoint*");
    }

    [Theory]
    [InlineData(" http://minio:9000")]
    [InlineData("https://s3.example.com ")]
    [InlineData("https://s3.example.com\t")]
    public void S3_endpoint_with_surrounding_whitespace_is_rejected_because_the_client_uses_it_untrimmed(string endpoint)
    {
        var s3 = CompleteS3();
        s3.Endpoint = endpoint;

        new FileStorageOptions { Backend = "s3", S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Struo:Files:S3:Endpoint*whitespace*Struo__Files__S3__Endpoint*");
    }

    [Theory]
    [InlineData("https://user:s3cret@s3.example.com")]
    [InlineData("https://s3cret@s3.example.com")]
    public void S3_endpoint_with_userinfo_is_rejected_and_the_message_does_not_echo_it(string endpoint)
    {
        var s3 = CompleteS3();
        s3.Endpoint = endpoint;

        var thrown = new FileStorageOptions { Backend = "s3", S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>().Which;

        thrown.Message.Should().Contain("Struo:Files:S3:Endpoint").And.Contain("user name or password")
            .And.Contain("Struo__Files__S3__Endpoint").And.NotContain("s3cret");
    }

    [Fact]
    public void A_malformed_S3_endpoint_message_does_not_echo_the_value()
    {
        var s3 = CompleteS3();
        s3.Endpoint = "not-a-uri-s3cret";

        new FileStorageOptions { Backend = "s3", S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .Which.Message.Should().NotContain("s3cret");
    }

    [Theory]
    [InlineData("http://minio:9000")]
    [InlineData("https://s3.eu-west-1.amazonaws.com")]
    public void S3_endpoint_http_and_https_uris_pass(string endpoint)
    {
        var s3 = CompleteS3();
        s3.Endpoint = endpoint;

        new FileStorageOptions { Backend = "s3", S3 = s3 }.Invoking(x => x.Validate()).Should().NotThrow();
    }

    [Theory]
    [InlineData("s3", 0)]
    [InlineData("s3", -1)]
    [InlineData("s3", 604801)]
    [InlineData("custom", 0)]
    [InlineData("custom", 604801)]
    public void Presign_ttl_outside_one_second_to_seven_days_fails(string backend, int ttl)
    {
        var s3 = CompleteS3();
        s3.PresignTtlSeconds = ttl;

        new FileStorageOptions { Backend = backend, S3 = s3 }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Struo:Files:S3:PresignTtlSeconds*1*604800*Struo__Files__S3__PresignTtlSeconds*");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(300)]
    [InlineData(604800)]
    public void Presign_ttl_within_range_passes(int ttl)
    {
        var s3 = CompleteS3();
        s3.PresignTtlSeconds = ttl;

        new FileStorageOptions { Backend = "s3", S3 = s3 }.Invoking(x => x.Validate()).Should().NotThrow();
    }

    [Fact]
    public void Custom_backend_needs_no_local_or_s3_settings() =>
        new FileStorageOptions { Backend = "custom", Local = new() { RootPath = "" } }
            .Invoking(x => x.Validate()).Should().NotThrow();

    [Fact]
    public void The_unknown_backend_message_lists_custom() =>
        new FileStorageOptions { Backend = "azure" }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*'azure'*'custom'*");

    [Fact]
    public void Valid_local_passes() =>
        new FileStorageOptions { Backend = "local", Local = new() { RootPath = "App_Data/uploads" } }
            .Invoking(x => x.Validate()).Should().NotThrow();

    [Fact]
    public void PresignedRedirect_defaults_to_false()
    {
        // Admin thumbnails consume /api/files/{id}/content directly; the safe default is to proxy
        // bytes through the API. Redirect-to-storage is a deployment opt-in.
        new FileStorageOptions().PresignedRedirect.Should().BeFalse();
    }

    [Fact]
    public void DefaultStatus_defaults_to_published() =>
        new FileStorageOptions().DefaultStatus.Should().Be("published");

    [Theory]
    [InlineData("published")]
    [InlineData("draft")]
    public void Allowed_default_status_passes(string status) =>
        new FileStorageOptions { DefaultStatus = status }
            .Invoking(x => x.Validate()).Should().NotThrow();

    [Theory]
    [InlineData("archived")]
    [InlineData("")]
    [InlineData("Published")]
    public void Unknown_default_status_throws_naming_the_key(string status) =>
        new FileStorageOptions { DefaultStatus = status }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Struo:Files:DefaultStatus*");

    [Fact]
    public void MaxUploadBytes_defaults_to_25_MiB() =>
        new FileStorageOptions().MaxUploadBytes.Should().Be(26_214_400);

    [Theory]
    [InlineData(1L)]
    [InlineData(26_214_400L)]
    [InlineData(FileStorageOptions.MaxUploadBytesCeiling)]
    public void MaxUploadBytes_inside_the_range_passes(long bytes) =>
        new FileStorageOptions { MaxUploadBytes = bytes }.Invoking(x => x.Validate()).Should().NotThrow();

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    [InlineData(FileStorageOptions.MaxUploadBytesCeiling + 1)]
    [InlineData(long.MaxValue)]
    public void MaxUploadBytes_outside_the_range_throws_naming_the_key_and_the_range(long bytes) =>
        new FileStorageOptions { MaxUploadBytes = bytes }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage($"*Struo:Files:MaxUploadBytes*between 1 and {FileStorageOptions.MaxUploadBytesCeiling}*");

    [Fact]
    public void The_ceiling_leaves_room_for_the_multipart_headroom_without_overflow() =>
        (long.MaxValue - FileStorageOptions.MaxUploadBytesCeiling)
            .Should().BeGreaterThanOrEqualTo(FileStorageOptions.UploadFramingHeadroomBytes);

    [Theory]
    [InlineData("image/png")]
    [InlineData("IMAGE/PNG")]
    [InlineData("Application/Vnd.Ms-Excel")]
    public void Allowed_content_types_that_are_bare_media_types_pass_in_any_casing(string entry) =>
        new FileStorageOptions { AllowedContentTypes = [entry, "text/plain"] }
            .Invoking(x => x.Validate()).Should().NotThrow();

    [Fact]
    public void An_allowed_content_type_with_parameters_fails_naming_the_key_the_entry_and_the_form_to_use() =>
        new FileStorageOptions { AllowedContentTypes = ["image/png", "Text/Plain; charset=utf-8"] }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("Struo:Files:AllowedContentTypes (environment variable Struo__Files__AllowedContentTypes__<index>) "
                + "entry 'Text/Plain; charset=utf-8' can never match an upload, because uploaded content types are "
                + "compared as bare media types and this entry has parameters. Use 'text/plain'.");

    [Theory]
    [InlineData("image/*")]
    [InlineData("*/*")]
    [InlineData("png")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("image/png, image/gif")]
    public void An_allowed_content_type_that_is_not_a_media_type_fails_naming_the_key_and_the_entry(string entry) =>
        new FileStorageOptions { AllowedContentTypes = [entry] }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage($"Struo:Files:AllowedContentTypes (environment variable Struo__Files__AllowedContentTypes__<index>) "
                + $"entry '{entry}' is not a media type such as 'image/png'; wildcards and lists are not supported.");

    [Fact]
    public void An_allowed_content_type_with_surrounding_blanks_fails_with_the_trimmed_form() =>
        new FileStorageOptions { AllowedContentTypes = [" image/png "] }
            .Invoking(x => x.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("Struo:Files:AllowedContentTypes (environment variable Struo__Files__AllowedContentTypes__<index>) "
                + "entry ' image/png ' can never match an upload, because uploaded content types are "
                + "compared as bare media types and this entry has surrounding blanks. Use 'image/png'.");
}
