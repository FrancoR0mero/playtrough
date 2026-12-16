using System.Text;
using System.Net;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Playtrough.Api.Data;
using Playtrough.Api.Models;
using Playtrough.Api.Moderation;
using Playtrough.Api.Recommendations;
using Playtrough.Api.Subscriptions;
using Playtrough.Api.OpenApi;
using Playtrough.Api.Repositories.Implementations;
using Playtrough.Api.Repositories.Interfaces;
using Playtrough.Api.Services.Implementations;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Interfaces;
using Playtrough.Api.Authorization;
using Playtrough.Api.Controllers;
using Playtrough.Api.Middleware;
using Playtrough.Api.RateLimiting;
using Playtrough.Api.Catalog;
using Playtrough.Api.Events;
using Playtrough.Api.Hubs;

var builder = WebApplication.CreateBuilder(args);
// Hosting's request-start log includes the query string used by browser WebSockets.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

// One-off command: bypass web startup, Identity seeding, JWT/email validation and hosted workers.
if (args.Contains("--backfill-gamebrain", StringComparer.Ordinal))
{
    builder.Services.AddGameCatalog(builder.Configuration, builder.Environment);
    var connection = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Database connection required.");
    builder.Services.AddDbContext<AppDbContext>(options => options.UseMySQL(connection));
    builder.Services.AddScoped<GameBrainBackfill>();
    using var commandApp = builder.Build();
    var commandServices = commandApp.Services;
    using var commandScope = commandServices.CreateScope();
    var options = commandServices.GetRequiredService<IOptions<GameBrainOptions>>().Value;
    if (!options.Enabled || builder.Configuration.GetValue<bool>("Catalog:UseFake"))
        throw new InvalidOperationException("Backfill requires GameBrain:Enabled=true and Catalog:UseFake=false.");
    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    var path = builder.Configuration["report"] ?? "gamebrain-backfill.jsonl";
    await using var report = new StreamWriter(path, append: true);
    Environment.ExitCode = await commandScope.ServiceProvider.GetRequiredService<GameBrainBackfill>().RunAsync(report, cancellation.Token);
    return;
}

// Controllers
builder.Services.AddOptions<TermsSettings>().BindConfiguration("Terms")
    .Validate(TermsSettings.IsValid, "Published terms require a version, effective date, responsible party, contact, terms and privacy sections.")
    .ValidateOnStart();
builder.Services.AddScoped<TermsService>();
builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
{
    var defaultResponse = options.InvalidModelStateResponseFactory;
    options.InvalidModelStateResponseFactory = context =>
    {
        if (context.ActionDescriptor is ControllerActionDescriptor commentAction && commentAction.ControllerTypeInfo.AsType() == typeof(TimelineCommentsController))
        {
            var isRead = HttpMethods.IsGet(context.HttpContext.Request.Method);
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Solicitud de comentarios inválida",
                Extensions = { ["code"] = isRead ? "invalid_filter" : "invalid_comment" } });
        }
        if (context.ActionDescriptor is ControllerActionDescriptor reactionAction && reactionAction.ControllerTypeInfo.AsType() == typeof(ReactionsController))
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Reacción inválida", Extensions = { ["code"] = "invalid_reaction" } });
        if (context.ActionDescriptor is ControllerActionDescriptor feedAction && feedAction.ControllerTypeInfo.AsType() == typeof(FeedController))
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Consulta de feed inválida", Extensions = { ["code"] = "invalid_filter" } });
        if (context.ActionDescriptor is ControllerActionDescriptor visibilityAction && visibilityAction.ControllerTypeInfo.AsType() == typeof(TimelineVisibilityController))
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Visibilidad de entrada inválida", Extensions = { ["code"] = "invalid_body" } });
        if (context.ActionDescriptor is ControllerActionDescriptor timelineAction && timelineAction.ControllerTypeInfo.AsType() == typeof(TimelineController))
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Consulta de línea de tiempo inválida", Extensions = { ["code"] = "invalid_filter" } });
        if (context.ActionDescriptor is ControllerActionDescriptor blocksAction && blocksAction.ControllerTypeInfo.AsType() == typeof(BlocksController))
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Solicitud inválida", Extensions = { ["code"] = "invalid_query" } });
        if (context.ActionDescriptor is ControllerActionDescriptor friendsAction &&
            friendsAction.ControllerTypeInfo.AsType() == typeof(FriendsController))
        {
            var friendsProblem = new ProblemDetails { Status = 400, Title = "Solicitud inválida" };
            friendsProblem.Extensions["code"] = "invalid_query";
            return new BadRequestObjectResult(friendsProblem);
        }
        if (context.ActionDescriptor is ControllerActionDescriptor avatarAction && avatarAction.ControllerTypeInfo.AsType() == typeof(AvatarsController))
            return new BadRequestObjectResult(new ProblemDetails { Status = 400, Title = "Avatar inválido", Extensions = { ["code"] = "invalid_avatar" } });
        if (context.ActionDescriptor is ControllerActionDescriptor profileAction &&
            profileAction.ControllerTypeInfo.AsType() == typeof(UsersController))
        {
            var profileProblem = new ProblemDetails { Status = 400, Title = "Perfil inválido" };
            profileProblem.Extensions["code"] = profileAction.ActionName == nameof(UsersController.UpdatePrivacy) ? "invalid_visibility" :
                profileAction.ActionName is nameof(UsersController.Search) or nameof(UsersController.Friends) or nameof(UsersController.Library) ? "invalid_query" : context.ModelState.Any(entry => entry.Value?.Errors.Count > 0 &&
                entry.Key.Contains("bio", StringComparison.OrdinalIgnoreCase)) ? "invalid_bio" : "invalid_username";
            return new BadRequestObjectResult(profileProblem);
        }
        if (context.ActionDescriptor is ControllerActionDescriptor reviewAction &&
            reviewAction.ControllerTypeInfo.AsType() == typeof(ReviewsController))
        {
            // Empty/null/malformed bodies must use the public review contract rather
            // than framework conversion messages or echoed JSON input.
            var invalidText = context.ModelState.Any(entry => entry.Value?.Errors.Count > 0 &&
                entry.Key.Contains("text", StringComparison.OrdinalIgnoreCase));
            var reviewProblem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "No se pudo completar la operación de reseñas",
            };
            reviewProblem.Extensions["code"] = reviewAction.ActionName == nameof(ReviewsController.List)
                ? "invalid_query" : invalidText ? "invalid_text" : "invalid_rating";
            return new BadRequestObjectResult(reviewProblem);
        }
        var response = defaultResponse(context);
        if (context.ActionDescriptor is ControllerActionDescriptor libraryAction &&
            libraryAction.ControllerTypeInfo.AsType() == typeof(LibraryController) &&
            response is ObjectResult { Value: ProblemDetails libraryProblem })
        {
            var errors = context.ModelState.Where(entry => entry.Value?.Errors.Count > 0).Select(entry => entry.Key).ToArray();
            libraryProblem.Extensions["code"] = libraryAction.ActionName == nameof(LibraryController.List) ? "invalid_query"
                : errors.Any(key => key.Contains("occurredOn", StringComparison.OrdinalIgnoreCase)) ? "invalid_date"
                : errors.Any(key => key.Contains("gameId", StringComparison.OrdinalIgnoreCase)) ? "game_not_found"
                : "invalid_status";
        }
        if (context.ActionDescriptor is ControllerActionDescriptor gamesAction &&
            gamesAction.ControllerTypeInfo.AsType() == typeof(GamesController) &&
            response is ObjectResult { Value: ProblemDetails gamesProblem })
        {
            var search = gamesAction.ActionName is nameof(GamesController.Search) or nameof(GamesController.Suggestions);
            gamesProblem.Extensions["code"] = search ? "invalid_query" : "invalid_game_id";
            gamesProblem.Title = search ? "Consulta inválida" : "ID de juego inválido";
            gamesProblem.Detail = search
                ? "Revisá la consulta y los parámetros de paginación."
                : "El ID externo debe ser un entero positivo.";
        }
        if (context.ActionDescriptor is ControllerActionDescriptor action &&
            action.ControllerTypeInfo.AsType() == typeof(AdminUsersController) &&
            action.ActionName == nameof(AdminUsersController.ChangeRole) &&
            context.ModelState.Any(entry => entry.Value?.Errors.Count > 0 &&
                !string.Equals(entry.Key, "id", StringComparison.OrdinalIgnoreCase)) &&
            response is ObjectResult { Value: ProblemDetails problem })
            problem.Extensions["code"] = "invalid_role";
        return response;
    };
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddGameCatalog(builder.Configuration, builder.Environment);

builder.Services.AddSingleton<IValidateOptions<RateLimitSettings>, RateLimitSettingsValidator>();
builder.Services.AddOptions<RateLimitSettings>()
    .BindSafely(builder.Configuration.GetSection(RateLimitSettings.SectionName))
    .ValidateOnStart();
builder.Services.AddRateLimiter(_ => { });
builder.Services.AddSingleton<IConfigureOptions<RateLimiterOptions>, ConfigureRateLimiting>();

builder.Services.AddOptions<TransportSettings>()
    .BindSafely(builder.Configuration.GetSection(TransportSettings.SectionName))
    .ValidateDataAnnotations()
    .Validate(settings => settings.KnownProxies.All(value => IPAddress.TryParse(value, out _)),
        "Transport:KnownProxies must contain valid IP addresses.")
    .Validate(settings => settings.KnownNetworks.All(value => System.Net.IPNetwork.TryParse(value, out _)),
        "Transport:KnownNetworks must contain valid CIDR networks.")
    .ValidateOnStart();
builder.Services.AddOptions<KestrelServerOptions>().Configure<IOptions<TransportSettings>>((options, settings) =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = settings.Value.MaxRequestBodySizeBytes;
});
builder.Services.AddOptions<HttpsRedirectionOptions>().Configure<IOptions<TransportSettings>>((options, settings) =>
    options.HttpsPort = settings.Value.HttpsPort);
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(30));
// PostConfigure overrides the framework's automatic forwarded-header defaults too.
builder.Services.AddOptions<ForwardedHeadersOptions>().PostConfigure<IOptions<TransportSettings>>((options, settings) =>
{
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var proxy in settings.Value.KnownProxies) options.KnownProxies.Add(IPAddress.Parse(proxy));
    foreach (var network in settings.Value.KnownNetworks) options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    options.ForwardLimit = settings.Value.ForwardLimit;
    options.ForwardedHeaders = options.KnownProxies.Count + options.KnownIPNetworks.Count == 0
        ? ForwardedHeaders.None : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

// EF Core - MySQL (Oracle provider MySql.EntityFrameworkCore).
// This provider exposes no ServerVersion/AutoDetect API: migration generation never
// needs a live server, and there is no server version to pin.
builder.Services.AddSingleton<IValidateOptions<ConnectionStringSettings>, ConnectionStringSettingsValidator>();
builder.Services.AddOptions<ConnectionStringSettings>()
    .BindSafely(builder.Configuration.GetSection(ConnectionStringSettings.SectionName))
    .ValidateOnStart();
builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseMySQL(services.GetRequiredService<IOptions<ConnectionStringSettings>>().Value.DefaultConnection));

// ASP.NET Core Identity (int keys).
// NIST SP 800-63B: length dominates strength, so a required symbol is NOT enforced.
builder.Services.AddIdentity<ApplicationUser, IdentityRole<int>>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider.ProviderName;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Password.RequiredLength = 8;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireDigit = true;
    options.Password.RequireNonAlphanumeric = false;
})
.AddEntityFrameworkStores<AppDbContext>()
.AddDefaultTokenProviders()
.AddTokenProvider<EmailConfirmationTokenProvider>(EmailConfirmationTokenProvider.ProviderName);

builder.Services.AddMemoryCache();
builder.Services.AddSingleton<IEmailConfirmationQueue, EmailConfirmationQueue>();
builder.Services.AddHostedService<EmailConfirmationWorker>();
builder.Services.AddOptions<EmailConfirmationSettings>()
    .BindSafely(builder.Configuration.GetSection(EmailConfirmationSettings.SectionName))
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<EmailConfirmationTokenProviderOptions>()
    .Configure<IOptions<EmailConfirmationSettings>>((options, settings) =>
    {
        options.Name = EmailConfirmationTokenProvider.ProviderName;
        options.TokenLifespan = TimeSpan.FromMinutes(settings.Value.TokenLifespanMinutes);
    });

builder.Services.AddSingleton<IValidateOptions<EmailSettings>, EmailSettingsValidator>();
builder.Services.AddOptions<EmailSettings>()
    .BindSafely(builder.Configuration.GetSection(EmailSettings.SectionName))
    .ValidateOnStart();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<IPasswordResetQueue, PasswordResetQueue>();
builder.Services.AddHostedService<PasswordResetWorker>();
builder.Services.AddOptions<PasswordResetSettings>()
    .BindSafely(builder.Configuration.GetSection(PasswordResetSettings.SectionName))
    .ValidateDataAnnotations()
    .Validate(settings => Uri.TryCreate(settings.FrontendBaseUrl, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.UserInfo),
        "PasswordReset:FrontendBaseUrl must be an absolute HTTP(S) URL without credentials, query or fragment.")
    .ValidateOnStart();
builder.Services.AddOptions<DataProtectionTokenProviderOptions>()
    .Configure<IOptions<PasswordResetSettings>>((options, settings) =>
        options.TokenLifespan = TimeSpan.FromMinutes(settings.Value.TokenLifespanMinutes));

builder.Services.AddSingleton<IValidateOptions<JwtSettings>, JwtSettingsValidator>();
builder.Services.AddOptions<JwtSettings>()
    .BindSafely(builder.Configuration.GetSection(JwtSettings.SectionName))
    .ValidateOnStart();

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
}).AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>>((options, settings) =>
    {
        var jwt = settings.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = "unique_name",
            RoleClaimType = "role",
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                if (JwtHubUserIdProvider.GetUserId(context.Principal) is not { } subject) return;
                var userId = int.Parse(subject, System.Globalization.CultureInfo.InvariantCulture);
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                if (await db.Users.AnyAsync(user => user.Id == userId && user.ClosedAt != null,
                    context.HttpContext.RequestAborted))
                    context.Fail("Account closed.");
            },
            OnMessageReceived = context =>
            {
                var request = context.Request;
                // Negotiate and the REST API keep using Authorization headers.
                if (HttpMethods.IsGet(request.Method)
                    && (request.Path.Equals(ChatHub.Path, StringComparison.OrdinalIgnoreCase)
                        || request.Path.Equals(NotificationHub.Path, StringComparison.OrdinalIgnoreCase))
                    && !request.Headers.ContainsKey("Authorization")
                    && request.Query.TryGetValue("access_token", out var token) && token.Count == 1)
                    context.Token = token[0];
                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.Headers.WWWAuthenticate = "Bearer";
                await Results.Problem(statusCode: StatusCodes.Status401Unauthorized,
                    title: "Unauthorized", detail: "A valid access token is required.")
                    .ExecuteAsync(context.HttpContext);
            },
            OnForbidden = context => Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden", detail: "You do not have permission to access this resource.")
                .ExecuteAsync(context.HttpContext),
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    options.AddPolicy(AppPolicies.RequireUser, policy =>
        policy.RequireAuthenticatedUser().RequireRole(AppRoles.User, AppRoles.Moderator, AppRoles.Admin));
    options.AddPolicy(AppPolicies.RequireModerator, policy =>
        policy.RequireAuthenticatedUser().RequireRole(AppRoles.Moderator, AppRoles.Admin));
    options.AddPolicy(AppPolicies.RequireAdmin, policy =>
        policy.RequireAuthenticatedUser().RequireRole(AppRoles.Admin));
});
builder.Services.AddOptions<AdminSeedSettings>()
    .BindSafely(builder.Configuration.GetSection(AdminSeedSettings.SectionName));
builder.Services.AddScoped<IdentitySeeder>();

// Application services
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAdminUserRepository, AdminUserRepository>();
builder.Services.AddScoped<IAdminUserService, AdminUserService>();
builder.Services.AddScoped<ILibraryRepository, LibraryRepository>();
builder.Services.AddScoped<ILibraryService, LibraryService>();
builder.Services.AddScoped<LibraryReports>();
builder.Services.AddScoped<ActivityReports>();
builder.Services.AddScoped<UserActivityReports>();
builder.Services.AddScoped<ModerationMetricsReports>();
builder.Services.AddScoped<SubscriptionMetricsReports>();
builder.Services.AddScoped<OutcomeReports>();
builder.Services.AddScoped<ReviewEngagementReports>();
builder.Services.AddScoped<GameTrendReports>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<TimelineWriter>();
builder.Services.AddScoped<TimelineBackfillService>();
builder.Services.AddSingleton<TimelineCursorCodec>();
builder.Services.AddScoped<TimelineQuery>();
builder.Services.AddScoped<TimelineEntryAccess>();
builder.Services.AddScoped<TimelineReactionTarget>();
builder.Services.AddScoped<TimelineCommentReactionTarget>();
builder.Services.AddScoped<ReactionService>();
builder.Services.AddScoped<TimelineCommentService>();
builder.Services.AddScoped<ITimelineService, TimelineService>();
builder.Services.AddScoped<GroupService>();
builder.Services.AddScoped<GroupClassificationService>();
builder.Services.AddScoped<GroupAccess>();
builder.Services.AddScoped<GroupMembershipService>();
builder.Services.AddScoped<IFeedService, FeedService>();
builder.Services.AddOptions<TimelineSettings>().BindConfiguration(TimelineSettings.SectionName)
    .ValidateDataAnnotations().Validate(s => s.DefaultLimit <= s.MaxLimit,
        "Timeline:DefaultLimit must not exceed MaxLimit.").ValidateOnStart();
builder.Services.AddOptions<FeedSettings>().BindConfiguration(FeedSettings.SectionName)
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddOptions<AvatarSettings>().BindConfiguration(AvatarSettings.SectionName).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton<IAvatarStorage, LocalAvatarStorage>();
builder.Services.AddSingleton<AvatarImageProcessor>();
builder.Services.AddScoped<IAvatarService, AvatarService>();
builder.Services.AddScoped<IPrivacyService, PrivacyService>();
builder.Services.AddScoped<IUserSearchService, UserSearchService>();
builder.Services.AddScoped<IFriendService, FriendService>();
builder.Services.AddScoped<IBlockService, BlockService>();
builder.Services.AddSingleton<Playtrough.Api.Events.IDomainEventPublisher, Playtrough.Api.Events.InMemoryDomainEventPublisher>();
builder.Services.AddOptions<FriendsSettings>().BindConfiguration(FriendsSettings.SectionName)
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<ProfileSettings>()
    .BindConfiguration(ProfileSettings.SectionName).ValidateDataAnnotations()
    .Validate(settings => settings.DefaultVisibility is Visibility.Public or Visibility.Private,
        "Profile default visibility must be Public or Private.")
    .Validate(settings => settings.ReservedUsernames is not null &&
        settings.ReservedUsernames.All(name => !string.IsNullOrWhiteSpace(name)), "Reserved usernames cannot be blank.")
    .ValidateOnStart();

// Swagger / OpenAPI
builder.Services.AddOptions<SwaggerSettings>()
    .BindSafely(builder.Configuration.GetSection(SwaggerSettings.SectionName))
    .ValidateOnStart();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Playtrough API",
        Version = "v1",
        Description = "API de la plataforma social para gamers Playtrough. " +
            "Autenticación con JWT, confirmación de email, recuperación y administración de usuarios. " +
            "Los errores usan ProblemDetails; extensions.code se serializa como code en la raíz cuando está disponible.",
    });
    options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, "Playtrough.Api.xml"));
    options.DocInclusionPredicate((document, description) =>
        (description.GroupName is null || description.GroupName == document) &&
        !new PathString("/" + description.RelativePath).StartsWithSegments("/api/test", StringComparison.OrdinalIgnoreCase) &&
        !new PathString("/" + description.RelativePath).StartsWithSegments("/__tests", StringComparison.OrdinalIgnoreCase));
    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Pegá el accessToken recibido en el login, sin agregar el prefijo Bearer. No uses el refreshToken.",
    });
    options.OperationFilter<AnonymousSecurityFilter>();
    options.SchemaFilter<DtoExamplesSchemaFilter>();
    options.OperationFilter<RegisterEndpointExamplesFilter>();
    options.OperationFilter<LoginEndpointExamplesFilter>();
    options.OperationFilter<RefreshEndpointExamplesFilter>();
    options.OperationFilter<AdminRoleExamplesFilter>();
    options.OperationFilter<GamesExamplesFilter>();
    options.SchemaFilter<ReviewsExamplesFilter>();
    options.OperationFilter<ReviewsExamplesFilter>();
    options.SchemaFilter<UsersExamplesFilter>();
    options.OperationFilter<UsersExamplesFilter>();
    options.SchemaFilter<FriendsExamplesFilter>();
    options.OperationFilter<FriendsExamplesFilter>();
    options.SchemaFilter<TimelineExamplesFilter>();
    options.OperationFilter<TimelineExamplesFilter>();
    options.OperationFilter<ApiDocumentationFilter>();
    options.OperationFilter<JsonOnlyContentFilter>();
    options.DocumentFilter<ApiDocumentationFilter>();
});

// Explicit origins only; an empty production configuration grants no CORS access.
builder.Services.AddOptions<CorsSettings>()
    .BindSafely(builder.Configuration.GetSection(CorsSettings.SectionName))
    .Validate(settings => settings.AllowedOrigins.All(CorsSettings.IsOrigin),
        "Cors:AllowedOrigins must contain absolute HTTP(S) origins without wildcards, credentials, paths, query or fragment.")
    .ValidateOnStart();
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>().Configure<IOptions<CorsSettings>>((options, settings) =>
{
    var origins = settings.Value.AllowedOrigins.Select(origin => origin.TrimEnd('/')).ToArray();
    options.AddPolicy("AngularDev", policy =>
    {
        policy.WithOrigins(origins)
            .WithMethods("GET", "POST", "PUT", "DELETE", "OPTIONS")
            .WithHeaders("Authorization", "Content-Type", "If-Match")
            .WithExposedHeaders("ETag", "Retry-After");
    });
    options.AddPolicy("Realtime", policy => policy.WithOrigins(origins)
        .WithMethods("GET", "POST", "DELETE", "OPTIONS")
        .WithHeaders("Authorization", "Content-Type", "X-Requested-With", "X-SignalR-User-Agent"));
});

builder.Services.AddSignalR(options => options.AddFilter<SanctionHubFilter>());
builder.Services.AddScoped<SanctionHubFilter>();
builder.Services.AddSingleton<SanctionConnections>();
if (!builder.Environment.IsEnvironment("Testing"))
    builder.Services.AddHostedService<SanctionConnectionWorker>();
builder.Services.AddSingleton<IUserIdProvider, JwtHubUserIdProvider>();
builder.Services.AddOptions<ChatSettings>().BindConfiguration("Chat")
    .Validate(settings => settings.WindowSeconds is >= 1 and <= 60 && settings.MessagesPerUser > 0
        && settings.GlobalMessages >= settings.MessagesPerUser, "Los límites del chat deben ser válidos.")
    .ValidateOnStart();
builder.Services.AddSingleton<ChatSendLimits>();
builder.Services.AddSingleton<ChatConnections>();
builder.Services.AddScoped<ChatMessageService>();
builder.Services.AddScoped<ChatHistoryService>();
builder.Services.AddScoped<NotificationStore>();
builder.Services.AddScoped<NotificationDelivery>();
builder.Services.AddScoped<NotificationCenter>();
builder.Services.AddScoped<NotificationPreferences>();
builder.Services.AddScoped<ContentReportService>();
builder.Services.AddTextModeration(builder.Configuration);
builder.Services.AddRecommendations(builder.Configuration);
if (!builder.Environment.IsEnvironment("Testing"))
    builder.Services.AddHostedService<TextModerationWorker>();
builder.Services.AddScoped<ModerationQueue>();
builder.Services.AddScoped<ModerationResolution>();
builder.Services.AddScoped<ModerationAppeals>();
builder.Services.AddScoped<SanctionAccess>();
builder.Services.AddScoped<AccountClosure>();
builder.Services.AddScoped<IOutboxHandler, AccountClosureEmailHandler>();
builder.Services.AddScoped<IOutboxHandler, ClosedAccountAvatarHandler>();
builder.Services.AddScoped<UserSanctions>();
builder.Services.AddScoped<ModerationAudit>();
builder.Services.AddScoped<SubscriptionCatalog>();
builder.Services.AddScoped<AccountSubscriptions>();
builder.Services.AddScoped<EntitlementService>();
builder.Services.AddScoped<PaymentHistory>();
builder.Services.AddSubscriptionCheckout(builder.Configuration, builder.Environment);
builder.Services.AddScoped<ModerationEvidenceRetention>();
if (!builder.Environment.IsEnvironment("Testing"))
    builder.Services.AddHostedService<ModerationEvidenceWorker>();
builder.Services.AddScoped<ContentModerationVisibility>();
builder.Services.AddScoped<SocialNotifications>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<FriendRequestSent>>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<FriendRequestAccepted>>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<TimelineEntryLiked>>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<TimelineEntryCommented>>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<GroupJoinRequested>>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<GroupJoinResolved>>();
builder.Services.AddScoped<IOutboxHandler, SocialNotificationHandler<GroupMemberRemoved>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<ModerationDecisionApplied>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<ModerationWarningIssued>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<AccountSuspensionIssued>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<ModerationContentRestored>>();
builder.Services.AddScoped<IOutboxHandler, ModerationCaseDismissedHandler>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<ModerationAppealResolved>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<SubscriptionActivated>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<PaymentFailed>>();
builder.Services.AddScoped<IOutboxHandler, EssentialNotificationHandler<SubscriptionExpired>>();
builder.Services.AddScoped<IOutboxHandler>(services =>
    ActivatorUtilities.CreateInstance<ChatMessageDelivery>(services, nameof(ChatMessageCreated)));
builder.Services.AddScoped<IOutboxHandler>(services =>
    ActivatorUtilities.CreateInstance<ChatMessageDelivery>(services, nameof(ChatMessageRemoved)));
builder.Services.AddScoped<OutboxProcessor>();
builder.Services.AddHostedService<OutboxWorker>();

// Health checks
builder.Services.AddHealthChecks();

var app = builder.Build();

// Validate before the seeder can open a database connection. Host startup also
// runs this validator, but that normally happens after this initialization block.
app.Services.GetRequiredService<IStartupValidator>().Validate();

await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().InitializeAsync();

// Pipeline
app.UseMiddleware<SecurityHeadersMiddleware>();
if (app.Environment.IsDevelopment()) app.UseDeveloperExceptionPage();
else app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // ApiExceptionHandler records safe diagnostics; avoid logging the raw exception twice.
    SuppressDiagnosticsCallback = _ => true,
});
app.UseMiddleware<GameCatalogExceptionMiddleware>();
app.UseMiddleware<LibraryExceptionMiddleware>();
app.UseMiddleware<ReviewExceptionMiddleware>();
app.UseMiddleware<ProfileExceptionMiddleware>();
app.UseMiddleware<TimelineExceptionMiddleware>();
app.UseMiddleware<FriendExceptionMiddleware>();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
var swaggerEnabled = app.Environment.IsDevelopment() &&
    app.Services.GetRequiredService<IOptions<SwaggerSettings>>().Value.Enabled;
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.DocumentTitle = "Playtrough API";
        options.SwaggerEndpoint("v1/swagger.json", "Playtrough API v1");
    });
}
else
{
    // Unknown paths normally encounter the fallback authorization policy. Keep
    // disabled documentation consistently unavailable (404), even without a JWT.
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next(context);
    });
}
app.UseRouting();
app.UseCors("AngularDev");
app.UseMiddleware<RequestBodyLimitMiddleware>();
app.UseMiddleware<RateLimitIdentityMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<AccountSuspensionMiddleware>();
app.UseAuthorization();
app.UseMiddleware<TermsAcceptanceMiddleware>();
app.MapControllers();
var realtime = app.MapGroup("").RequireCors("Realtime")
    .RequireAuthorization(policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => JwtHubUserIdProvider.GetUserId(context.User) is not null));
realtime.MapHub<ChatHub>(ChatHub.Path, options => options.CloseOnAuthenticationExpiration = true);
realtime.MapHub<NotificationHub>(NotificationHub.Path, options => options.CloseOnAuthenticationExpiration = true);
if (app.Environment.IsDevelopment())
{
    app.MapGet("/api/test/user", () => Results.Ok(new { message = "User access granted." }))
        .RequireAuthorization(AppPolicies.RequireUser);
    app.MapGet("/api/test/moderator", () => Results.Ok(new { message = "Moderator access granted." }))
        .RequireAuthorization(AppPolicies.RequireModerator);
    app.MapGet("/api/test/admin", () => Results.Ok(new { message = "Admin access granted." }))
        .RequireAuthorization(AppPolicies.RequireAdmin);
}
// Public liveness check: no database, credentials or internal state in the response.
app.MapHealthChecks("/health").AllowAnonymous();
app.Run();

// Exposes the entry point to WebApplicationFactory without changing the API pipeline.
public partial class Program { }
