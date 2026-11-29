# One build stage, two runtime targets: `web` and `ingest`.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props .editorconfig HouseChat.sln ./
COPY src/HouseChat.Domain/HouseChat.Domain.csproj src/HouseChat.Domain/
COPY src/HouseChat.Data/HouseChat.Data.csproj src/HouseChat.Data/
COPY src/HouseChat.Ui/HouseChat.Ui.csproj src/HouseChat.Ui/
COPY src/HouseChat.Web/HouseChat.Web.csproj src/HouseChat.Web/
COPY src/HouseChat.Ingest/HouseChat.Ingest.csproj src/HouseChat.Ingest/
RUN dotnet restore src/HouseChat.Web/HouseChat.Web.csproj && dotnet restore src/HouseChat.Ingest/HouseChat.Ingest.csproj
COPY src/ src/
RUN dotnet publish src/HouseChat.Web/HouseChat.Web.csproj -c Release -o /out/web --no-restore \
 && dotnet publish src/HouseChat.Ingest/HouseChat.Ingest.csproj -c Release -o /out/ingest --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS web
WORKDIR /app
COPY --from=build /out/web .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "HouseChat.Web.dll"]

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS ingest
WORKDIR /app
COPY --from=build /out/ingest .
USER $APP_UID
ENTRYPOINT ["dotnet", "HouseChat.Ingest.dll"]
