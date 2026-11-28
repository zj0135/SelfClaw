using System.Net;
using System.Text;

internal sealed class DemoHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const string stream = """
            data: {"id":"demo","object":"chat.completion.chunk","created":0,"model":"demo-model","choices":[{"index":0,"delta":{"role":"assistant","content":"Standalone streaming works."},"finish_reason":null}]}

            data: {"id":"demo","object":"chat.completion.chunk","created":0,"model":"demo-model","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

            data: [DONE]


            """;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(stream, Encoding.UTF8, "text/event-stream")
        });
    }
}
