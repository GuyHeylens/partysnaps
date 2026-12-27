using Amazon;
using Amazon.S3;
using Amazon.S3.Model;

namespace PartySnaps.Web.Services;

/// <summary>Hetzner Object Storage (S3-compatibel). Foto's zijn enkel bereikbaar via tijdelijke, ondertekende links.</summary>
public class PhotoStorage
{
    readonly AmazonS3Client client;
    readonly string bucket;
    readonly string prefix;
    readonly Protocol protocol;

    public PhotoStorage(IConfiguration config)
    {
        string Required(string key) => config[key] is { Length: > 0 } v ? v : throw new InvalidOperationException($"{key} is niet ingesteld.");
        var serviceUrl = Required("Storage:S3:ServiceUrl");
        bucket = Required("Storage:S3:BucketName");
        prefix = Required("Storage:S3:Prefix").Trim('/');
        protocol = serviceUrl.StartsWith("https://") ? Protocol.HTTPS : Protocol.HTTP;
        // Hetzner aanvaardt enkel SigV4 met zijn eigen regio
        AWSConfigsS3.UseSignatureVersion4 = true;
        client = new AmazonS3Client(Required("Storage:S3:AccessKeyId"), Required("Storage:S3:SecretAccessKey"), new AmazonS3Config
        {
            ServiceURL = serviceUrl,
            ForcePathStyle = true,
            AuthenticationRegion = config["Storage:S3:Region"] ?? "nbg1",
        });
        PublicUrlBase = $"{serviceUrl.TrimEnd('/')}/{bucket}/";
    }

    public string PublicUrlBase { get; }

    public string KeyFor(Guid partyId, string fileName) => $"{prefix}/{partyId}/{fileName}";

    public Task UploadAsync(string key, Stream content, string contentType, CancellationToken ct = default) =>
        client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false,
        }, ct);

    /// <summary>Sleutel en grootte van alle bestanden in onze map.</summary>
    public async Task<Dictionary<string, long>> ListAsync()
    {
        var files = new Dictionary<string, long>();
        var request = new ListObjectsV2Request { BucketName = bucket, Prefix = prefix + "/" };
        ListObjectsV2Response response;
        do
        {
            response = await client.ListObjectsV2Async(request);
            foreach (var file in response.S3Objects) files[file.Key] = file.Size;
            request.ContinuationToken = response.NextContinuationToken;
        } while (response.IsTruncated);
        return files;
    }

    public Task DeleteAsync(string key) => client.DeleteObjectAsync(bucket, key);

    public async Task<Stream> OpenAsync(string key, CancellationToken ct) =>
        (await client.GetObjectAsync(bucket, key, ct)).ResponseStream;

    public string GetUrl(string key) => client.GetPreSignedURL(new GetPreSignedUrlRequest
    {
        BucketName = bucket,
        Key = key,
        Verb = HttpVerb.GET,
        Expires = DateTime.UtcNow.AddHours(2),
        Protocol = protocol,
    });
}
