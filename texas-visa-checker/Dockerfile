FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY ["src/TexasVisaChecker/TexasVisaChecker.csproj", "src/TexasVisaChecker/"]
RUN dotnet restore "src/TexasVisaChecker/TexasVisaChecker.csproj"
COPY . .
WORKDIR "/src/src/TexasVisaChecker"
RUN dotnet publish "TexasVisaChecker.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Official Playwright .NET runtime image includes OS libs & Chromium dependencies
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

# Install Playwright Chromium + OS dependencies cleanly during image build
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
COPY --from=build /app/publish .
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && dotnet exec --runtimeconfig /app/TexasVisaChecker.runtimeconfig.json --depsfile /app/TexasVisaChecker.deps.json /app/Microsoft.Playwright.dll install chromium --with-deps \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD curl -fsS http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "TexasVisaChecker.dll"]
