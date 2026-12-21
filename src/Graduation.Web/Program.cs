
using Graduation.Application.Applications;
using Graduation.Infrastructure.Applications;
using Graduation.Application.Favorites;
using Graduation.Infrastructure.Favorites;
using Graduation.Application.Users;
using Graduation.Infrastructure.Users;
using Graduation.Application.Authentication;
using Graduation.Application.Statistics;
using Graduation.Application.Topics;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Statistics;
using Graduation.Infrastructure.Topics;
using Graduation.Application.Audit;
using Graduation.Application.Results;
using Graduation.Infrastructure.Audit;
using Graduation.Infrastructure.Results;
using Graduation.Web.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Graduation.Web;

public static class Program
{
    public static Task Main(string[] args) => Build(WebApplication.CreateBuilder(args)).RunAsync();

    public static WebApplication Build(WebApplicationBuilder builder)
    {
        var sql = builder.Configuration.GetConnectionString("Graduation");
        var requireHttps = !string.IsNullOrWhiteSpace(sql);
        if (requireHttps)
            builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
        builder.Services.AddSingleton<IAccountAuthStore>(new SqlAccountAuthStore(sql));
        builder.Services.AddRoleManagement(sql);
        builder.Services.AddSingleton<IUserStore>(new SqlUserStore(sql));
        builder.Services.AddSingleton<IAuditLogStore>(new SqlAuditLogStore(sql));
        builder.Services.AddScoped<PasswordSignIn>();
        builder.Services.AddScoped<CookieSessionEvents>();
        builder.Services.AddSingleton<LoginRateLimit>();
        builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        builder.Services.AddControllersWithViews(options =>
        {
            options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            options.Filters.Add<RequestErrorFilter>();
        });
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.LoginPath = "/login";
            options.Cookie.Name = "__Host-Graduation";
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
            options.SlidingExpiration = true;
            options.EventsType = typeof(CookieSessionEvents);
        });

        builder.Services.AddSingleton<IApplicationStore>(new SqlApplicationStore(sql));
        builder.Services.AddSingleton<ILateRequestStore>(new SqlLateRequestStore(sql));
        builder.Services.AddSingleton<IResultReleaseStore>(new SqlResultReleaseStore(sql));
        builder.Services.AddSingleton<IFavoriteStore>(new SqlFavoriteStore(sql));
        builder.Services.AddBatchManagement(sql);
        builder.Services.AddSingleton<IStatisticsStore>(new SqlStatisticsStore(sql));
        builder.Services.AddSingleton<ITopicStore>(new SqlTopicStore(sql));
        var pdfDirectory = builder.Configuration["Applications:PdfDirectory"];
        if (string.IsNullOrWhiteSpace(pdfDirectory))
            pdfDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "application-pdfs");
        builder.Services.AddSingleton(new ApplicationPdfs(pdfDirectory, builder.Environment.WebRootPath));
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            });
            await next(context);
        });
        app.UseExceptionHandler(error => error.Run(context => RequestError.WriteAsync(context, 500)));
        app.UseHttpsRedirection();
        app.UseStatusCodePages(context =>
            RequestError.WriteAsync(context.HttpContext, context.HttpContext.Response.StatusCode));
        app.Use(async (context, next) =>
        {
            if (requireHttps && !context.Request.IsHttps)
            {
                await RequestError.WriteAsync(context, 400, "请通过 HTTPS 访问系统。");
                return;
            }

            try
            {
                await next(context);
            }
            catch (AuthenticationUnavailableException)
            {
                await RequestError.WriteAsync(context, 503, "登录服务暂不可用，请稍后重试。");
            }
        });
        app.UseStaticFiles();
        app.UseRouting();
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            if (context.Features.Get<AccountSession>() is { MustChangePassword: true }
                && context.GetEndpoint()?.Metadata.GetMetadata<AllowDuringPasswordChangeAttribute>() is null)
            {
                if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                {
                    context.Response.Redirect(CookieSessionEvents.PasswordPath);
                }
                else
                {
                    await RequestError.WriteAsync(context, 403, "请先修改密码，再进行其他操作。");
                }
                return;
            }

            await next(context);
        });
        app.UseAuthorization();
        app.MapGet("/", () => Results.Redirect("/workspace"));
        app.MapControllers().RequireAuthorization();
        return app;
    }
}
