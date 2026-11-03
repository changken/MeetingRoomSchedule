using System.Net.Http.Headers;

namespace IntegrationTests;

[Collection(nameof(IntegrationTestCollection))]
public abstract class BaseIntegrationTest
{
    protected BaseIntegrationTest(IntegrationTestWebAppFactory factory)
    {
        // xunit 每個測試都會建立新的實例；在此還原假時鐘，避免測試間互相影響
        factory.Clock.Reset();
        HttpClient = factory.CreateClient();
    }

    protected HttpClient HttpClient { get; }

    protected void Authenticate(string accessToken)
    {
        HttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    }
}
