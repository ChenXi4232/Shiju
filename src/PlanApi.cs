using System.Net.Http;
using System.Net.ServerSentEvents;

namespace Shiju;

// Direct ChatGPT plan requests. The caller owns authorization and account selection.
internal static class PlanApi
{
    const string Endpoint="https://api.openai.com/v1/";
    static readonly JsonElement FullSchema=LoadSchema();
    static readonly JsonElement BackgroundSchema=JsonSerializer.Deserialize<JsonElement>(
        """{"type":"object","properties":{"background":{"type":"string"}},"required":["background"],"additionalProperties":false}""");

    static JsonElement LoadSchema()
    {
        using var file=typeof(PlanApi).Assembly.GetManifestResourceStream("Shiju.summary.schema.json")
            ??throw new IOException("缺少摘录格式定义。");
        return JsonSerializer.Deserialize<JsonElement>(file);
    }
    static JsonElement Get(JsonElement obj,string key)=>
        obj.ValueKind==JsonValueKind.Object&&obj.TryGetProperty(key,out var value)?value:default;
    static string Text(JsonElement obj,string key)=>
        Get(obj,key) is {ValueKind:JsonValueKind.String} value?value.GetString()!.Trim():"";
    static IEnumerable<JsonElement> Items(JsonElement obj,string key)=>
        Get(obj,key) is {ValueKind:JsonValueKind.Array} list?list.EnumerateArray():Enumerable.Empty<JsonElement>();

    static IOException Failure(int status,string code)=>new(code switch
    {
        "subscription_sharing_usage_limit_exceeded"=>"拾句或 ChatGPT 订阅已达到用量上限，请查看 ChatGPT 的用量设置。",
        "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable"=>"暂时无法核对订阅或用量，请稍后重试。",
        "subscription_sharing_user_not_eligible"=>"当前账号或工作区无法使用订阅整理，请检查工作区权限。",
        "subscription_sharing_unsupported_capability"=>"当前订阅不支持该模型或请求选项，请在设置中调整。",
        _=>status switch
        {
            400=>"ChatGPT 未接受整理请求，请检查模型、推理强度和输出格式支持。",
            403=>"ChatGPT 拒绝了请求，请核对工作区权限、订阅授权和可用地区。",
            429=>"请求频繁或已达到用量上限，请查看 ChatGPT 用量后稍后再试。",
            >=500=>"ChatGPT 服务暂不可用，请稍后重试。",
            _=>"ChatGPT 未完成请求，请检查登录和网络后重试。"
        }
    });

    static async Task<HttpResponseMessage> Send(HttpClient http,string token,string? body,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(token))throw new UnauthorizedAccessException("请先登录 ChatGPT。");
        using var request=body==null?new HttpRequestMessage(HttpMethod.Get,Endpoint+"models"):
            new HttpRequestMessage(HttpMethod.Post,Endpoint+"responses"){Content=new StringContent(body,Encoding.UTF8,"application/json")};
        request.Headers.Authorization=new("Bearer",token);
        request.Headers.Accept.ParseAdd(body==null?"application/json":"text/event-stream");
        var reply=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
        if(reply.IsSuccessStatusCode)return reply;
        using(reply)
        {
            int status=(int)reply.StatusCode;
            if(status==401)throw new UnauthorizedAccessException("ChatGPT 授权无效，请检查登录状态。");
            // Raw error bodies can contain prompts. Only map known error codes to local messages.
            string code="";
            try
            {
                using var error=JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                code=Text(Get(error.RootElement,"error"),"code");
            }
            catch(JsonException){}
            throw Failure(status,code);
        }
    }

    public static async Task<ModelInfo[]> Models(HttpClient http,string accessToken,CancellationToken ct)
    {
        try
        {
            using var reply=await Send(http,accessToken,null,ct).ConfigureAwait(false);
            using var catalog=JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var result=new List<ModelInfo>();
            foreach(var item in Items(catalog.RootElement,"models"))
            {
                var slug=Text(item,"slug");
                if(slug==""||Text(item,"visibility")!="list"||result.Any(m=>m.Id==slug))continue;
                var name=Text(item,"display_name");
                var efforts=Items(item,"supported_reasoning_levels").Concat(Items(item,"supported_reasoning_efforts"))
                    .Select(v=>v.ValueKind==JsonValueKind.String?v.GetString()!.Trim():Text(v,"effort"))
                    .Where(x=>x!="").Distinct().ToArray();
                result.Add(new ModelInfo(slug,efforts.Length==0?["默认"]:efforts,name==""?slug:name));
            }
            if(result.Count==0)throw new IOException("此 ChatGPT 账号未返回可用模型，请检查订阅授权。");
            return result.ToArray();
        }
        catch(JsonException){throw new IOException("无法读取 ChatGPT 模型列表。");}
        catch(HttpRequestException){throw new IOException("无法连接 ChatGPT 获取模型，请检查网络。");}
    }

    public static async Task<Summary> Summarize(HttpClient http,string accessToken,Note note,Evidence evidence,
        BackgroundPolicy policy,bool onlyBackground,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(note.Model))throw new IOException("请先选择 ChatGPT 整理模型。");
        var body=new Dictionary<string,object>{
            ["model"]=note.Model,["store"]=false,["stream"]=true,
            ["input"]=new[]{new{role="user",content=Background.Prompt(note,evidence,policy,onlyBackground)}},
            ["text"]=new{format=new{type="json_schema",name=onlyBackground?"shiju_background":"shiju_summary",
                strict=true,schema=onlyBackground?BackgroundSchema:FullSchema}}
        };
        if(note.Effort is not ("" or "默认" or "default" or "auto"))body["reasoning"]=new{effort=note.Effort};
        try
        {
            using var reply=await Send(http,accessToken,JsonSerializer.Serialize(body,Vault.Json),ct).ConfigureAwait(false);
            using var stream=await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var partial=new StringBuilder();
            await foreach(var item in SseParser.Create(stream).EnumerateAsync(ct).ConfigureAwait(false))
            {
                if(item.Data=="[DONE]")break;
                using var message=JsonDocument.Parse(item.Data);
                var evt=message.RootElement;
                var response=Get(evt,"response");
                string kind=Text(evt,"type");
                switch(kind==""?item.EventType:kind)
                {
                    case "response.output_text.delta":
                        // A fragment may start or end with whitespace inside a JSON string.
                        if(Get(evt,"delta") is {ValueKind:JsonValueKind.String} piece)partial.Append(piece.GetString());
                        break;
                    case "response.failed":
                    case "error":
                        string code=Text(Get(response,"error"),"code");
                        if(code=="")code=Text(Get(evt,"error"),"code");
                        throw Failure(0,code==""?Text(evt,"code"):code);
                    case "response.incomplete":throw new IOException("ChatGPT 返回的内容不完整，未应用结果。");
                    case "response.completed":
                        if(response.ValueKind!=JsonValueKind.Object||Text(response,"status") is not ("" or "completed"))
                            throw new IOException("ChatGPT 未确认完成，未应用结果。");
                        var final=new StringBuilder();
                        foreach(var part in Items(response,"output").SelectMany(output=>Items(output,"content")))
                        {
                            if(Text(part,"type")=="refusal")throw new IOException("ChatGPT 未能处理这段材料，请核对内容。");
                            if(Text(part,"type")=="output_text")final.Append(Text(part,"text"));
                        }
                        var total=Get(Get(response,"usage"),"total_tokens");
                        long? tokens=total.ValueKind==JsonValueKind.Number&&total.TryGetInt64(out var value)&&value>=0?value:null;
                        return Parse((final.Length>0?final:partial).ToString(),note,onlyBackground) with{Tokens=tokens};
                }
            }
            throw new IOException("ChatGPT 响应中断，未应用部分结果。");
        }
        catch(JsonException){throw new IOException("ChatGPT 返回的整理内容格式无效，未应用结果。");}
        catch(HttpRequestException){throw new IOException("无法连接 ChatGPT 完成整理，请检查网络。");}
    }

    static Summary Parse(string text,Note note,bool onlyBackground)
    {
        using var data=JsonDocument.Parse(text);
        var root=data.RootElement;
        var background=Text(root,"background");
        if(background=="")throw new IOException("ChatGPT 未生成有效背景。");
        if(onlyBackground)return new(note.Title,background,note.Insight,[..note.Tags]);
        string title=Text(root,"title"),insight=Text(root,"insight");
        string[] tags=Items(root,"tags").Select(tag=>tag.ValueKind==JsonValueKind.String?tag.GetString()!.Trim():"").ToArray();
        if(title==""||insight==""||tags.Length==0||tags.Any(t=>t==""))throw new IOException("ChatGPT 返回的整理内容不完整。");
        return new(title,background,insight,tags);
    }
}
