FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Project files first, so the restore layer is cached until dependencies change.
COPY Directory.Build.props ./
COPY src/MarketingKanban.Domain/MarketingKanban.Domain.csproj src/MarketingKanban.Domain/
COPY src/MarketingKanban.Application/MarketingKanban.Application.csproj src/MarketingKanban.Application/
COPY src/MarketingKanban.Infrastructure/MarketingKanban.Infrastructure.csproj src/MarketingKanban.Infrastructure/
COPY src/MarketingKanban.Api/MarketingKanban.Api.csproj src/MarketingKanban.Api/
RUN dotnet restore src/MarketingKanban.Api/MarketingKanban.Api.csproj
COPY src/ src/
RUN dotnet publish src/MarketingKanban.Api/MarketingKanban.Api.csproj -c Release -o /app/publish --no-restore
# licences.txt, of the packages that were published. Fails when one has no licence, or one we don't accept (#241).
COPY tools/ tools/
RUN dotnet run --project tools/MarketingKanban.Licences -c Release -- /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
# Attachment storage lives on a named volume mounted here. Creating the directory owned by the
# non-root app user means a fresh volume inherits that ownership and the app can write to it.
RUN mkdir -p /data/attachments && chown -R app:app /data
COPY --from=build /app/publish .
USER app
# The aspnet image already listens on 8080 (HTTP_PORTS); don't set ASPNETCORE_URLS on top of it.
ENV ATTACHMENTS_PATH=/data/attachments
EXPOSE 8080
ENTRYPOINT ["dotnet", "MarketingKanban.Api.dll"]
