using System.Net;
using System.Net.Http;

namespace Shiju;

internal static class PlanApiChecks
{
    internal sealed class Mock : HttpMessageHandler
    {
        public string Reply="";
        public HttpStatusCode Status=HttpStatusCode.OK;
        public string Sent="";
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            bool catalog=request.Method==HttpMethod.Get;
            Check(request.RequestUri?.AbsoluteUri=="https://api.openai.com/v1/"+(catalog?"models":"responses"));
            Check(request.Headers.Authorization?.ToString()=="Bearer synthetic-access");
            Sent=request.Content==null?"":await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(Status){Content=new StringContent(Reply,Encoding.UTF8,catalog?"application/json":"text/event-stream")};
        }
    }
    static void Check(bool test)
    {
        if(!test)throw new Exception("Plan API fixture failed.");
    }
    static string Event(object e)=>"data: "+JsonSerializer.Serialize(e,Vault.Json)+"\r\n\r\n";

    public static async Task Run()
    {
        var mock=new Mock();
        using var http=new HttpClient(mock);
        mock.Reply="""
            {"models":[{"slug":"hidden","visibility":"hide"},
             {"slug":"first","display_name":"First","visibility":"list","supported_reasoning_levels":[{"effort":"low"},{"effort":"medium"}]},
             {"slug":"second","visibility":"list"}]}
            """;
        var models=await PlanApi.Models(http,"synthetic-access",default);
        Check(models.Length==2&&models[0].Id=="first"&&models[0].Display=="First"&&models[0].Efforts.SequenceEqual(["low","medium"]));
        Check(models[1].Efforts.Single()=="默认");
        var note=new Note{Model="first",Effort="low",Quote="原句",Title="原标题",Insight="原启发",Thought="PRIVATE_TEST",Tags=["保留"]};
        var policy=new BackgroundPolicy(0,"只整理证据",false);
        var evidence=Background.Build(note,policy,null);
        Task<Summary> RunRequest(bool preview=false)=>PlanApi.Summarize(http,"synthetic-access",note,evidence,policy,preview,default);
        var raw="""{"title":"标题","insight":"启发","tags":["方法","检验","研究"],"background":"新背景"}""";
        mock.Reply=": heartbeat\r\n\r\n"+Event(new{type="response.completed",response=new{
            status="completed",usage=new{total_tokens=421},output=new[]{new{type="message",content=new[]{new{type="output_text",text=raw}}}}}});
        var summary=await RunRequest();
        Check(summary.Tokens==421&&summary.Title=="标题"&&summary.Tags.Length==3&&summary.Insight=="启发"&&summary.Background=="新背景");
        var body=JsonSerializer.Deserialize<JsonElement>(mock.Sent);
        Check(body.GetProperty("model").GetString()=="first"&&body.GetProperty("reasoning").GetProperty("effort").GetString()=="low");
        Check(!body.GetProperty("store").GetBoolean()&&body.GetProperty("stream").GetBoolean()&&!body.TryGetProperty("tools",out _));
        Check(body.GetProperty("input")[0].GetProperty("content").GetString()==Background.Prompt(note,evidence,policy,false));
        Check(!mock.Sent.Contains("PRIVATE_TEST")&&!mock.Sent.Contains("synthetic-access"));
        var format=body.GetProperty("text").GetProperty("format");
        Check(format.GetProperty("strict").GetBoolean()&&format.GetProperty("schema").GetProperty("required").GetArrayLength()==4);

        note.Model="second";note.Effort="默认";
        var deltas=Event(new{type="response.output_text.delta",delta="{\"background\":\"A "})+
            Event(new{type="response.output_text.delta",delta="B\"}"});
        mock.Reply=deltas+Event(new{type="response.completed",response=new{status="completed"}});
        var preview=await RunRequest(true);
        Check(preview.Background=="A B"&&preview.Title==note.Title&&preview.Tags.Single()=="保留"&&preview.Tokens==null);
        var previewBody=JsonSerializer.Deserialize<JsonElement>(mock.Sent);
        Check(!previewBody.TryGetProperty("reasoning",out _));
        Check(previewBody.GetProperty("text").GetProperty("format").GetProperty("schema").GetProperty("required").GetArrayLength()==1);
        foreach(var suffix in new[]{"",Event(new{type="response.incomplete"}),
            Event(new{type="response.failed",response=new{error=new{code="subscription_sharing_usage_limit_exceeded",message="PRIVATE_TEST"}}})})
        {
            int calls=mock.Calls;
            mock.Reply=deltas+suffix;
            try{await RunRequest(true);throw new Exception("Partial result accepted.");}
            catch(IOException ex){Check(!ex.Message.Contains("PRIVATE_TEST")&&mock.Calls==calls+1);}
        }
        mock.Reply="""{"detail":"PRIVATE_TEST"}""";
        mock.Status=HttpStatusCode.Unauthorized;
        try{await RunRequest();throw new Exception("Unauthorized result accepted.");}
        catch(UnauthorizedAccessException ex){Check(!ex.Message.Contains("PRIVATE_TEST"));}
        Console.WriteLine("OK Plan OAuth models, schema, request privacy, SSE completion, usage, errors");
    }
}
