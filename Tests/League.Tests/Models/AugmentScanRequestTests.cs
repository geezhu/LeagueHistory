using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

public class AugmentScanRequestTests
{
    private const string Session = "instance:game";
    private const string Id = "0123456789abcdef0123456789abcdef";
    private const long Now = 1_800_000_000_000;

    [Fact]
    public void Parse_FreshRequestForThisGame_ReadsIt()
    {
        var request = AugmentScanRequest.Parse(Request(), Session, Now);

        Assert.Equal(new AugmentScanRequest(Id, Session, Now - 1000), request);
    }

    [Theory]
    [InlineData("protocol", 2)]
    [InlineData("session", "instance:earlier-game")]
    [InlineData("id", "not-a-guid")]
    [InlineData("createdAt", Now - 6000)]
    [InlineData("createdAt", Now + 1)]
    [InlineData("createdAt", "soon")]
    public void Parse_FieldWrongOrStale_IgnoresTheRequest(string field, object value)
    {
        var request = Request();
        request[field] = JToken.FromObject(value);

        Assert.Null(AugmentScanRequest.Parse(request, Session, Now));
    }

    [Fact]
    public void Parse_OutsideAGame_IgnoresTheRequest()
    {
        var request = Request();
        request["session"] = "";

        Assert.Null(AugmentScanRequest.Parse(request, "", Now));
    }

    private static JObject Request() =>
        new()
        {
            ["protocol"] = 1,
            ["id"] = Id,
            ["session"] = Session,
            ["createdAt"] = Now - 1000,
        };
}
