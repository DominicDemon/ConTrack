using ContractManagement.API.Internal;

namespace ContractManagement.Tests.Application;

public class OnlyOfficeEndpointsTests
{
    [Fact]
    public void Sign_matches_the_standard_HS256_example()
    {
        var token = OnlyOfficeEndpoints.Sign(
            new
            {
                sub = "1234567890",
                name = "John Doe",
                iat = 1516239022,
            },
            "your-256-bit-secret"
        );
        Assert.Equal(
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIiwibmFtZSI6IkpvaG4gRG9lIiwiaWF0IjoxNTE2MjM5MDIyfQ.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c",
            token
        );
    }
}
