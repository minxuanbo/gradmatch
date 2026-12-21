using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Graduation.Web;

public sealed record RequestError(int Status, string Message)
{
    public static bool WantsPage(HttpRequest request) =>
        request.GetTypedHeaders().Accept?.Any(item =>
            item.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) && item.Quality != 0) == true;

    public ViewResult Page() => new()
    {
        StatusCode = Status,
        ViewName = "~/Views/Shared/RequestError.cshtml",
        ViewData = new ViewDataDictionary<RequestError>(new EmptyModelMetadataProvider(), new ModelStateDictionary())
        {
            Model = this
        }
    };

    public static Task WriteAsync(HttpContext context, int status, string? message = null)
    {
        context.Response.StatusCode = status;
        message ??= status switch
        {
            400 => "请求未完成，请刷新页面后重试。若页面已过期，请重新打开原页面。",
            401 => "登录状态已失效，请重新登录。",
            403 => "当前账号无权访问该资源。",
            404 => "页面不存在，或对应的记录已被删除。",
            405 => "当前操作不支持此访问方式，请从工作区重新进入。",
            409 => "记录已发生变化，请重新查看最新状态。",
            413 when context.Request.Path.StartsWithSegments("/users/import") => "请上传不超过 1 MB 的 .xlsx 文件。",
            413 => "上传内容过大，请选择不超过 5 MB 的 PDF 文件。",
            429 => "操作过于频繁，请稍后再试。",
            500 => "暂时无法处理请求，请稍后重试。",
            _ => "请求未完成，请刷新页面后重试。"
        };
        if (WantsPage(context.Request))
            return new RequestError(status, message).Page().ExecuteResultAsync(
                new ActionContext(context, new RouteData(), new ActionDescriptor()));

        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(message);
    }
}

// Keep controller-provided guidance, including concurrency errors, without
// changing the response format for non-browser clients or existing form views.
public sealed class RequestErrorFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { StatusCode: int status, Value: string message }
            && status >= 400 && RequestError.WantsPage(context.HttpContext.Request))
            context.Result = new RequestError(status, message).Page();
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
