FROM busybox:1.37.0 AS pdf-tools
ADD --checksum=sha256:a6d077d0a95eed5a2eba715b2dae06be954f624ccbf85758a03f389ded33118c https://github.com/typst/typst/releases/download/v0.15.1/typst-x86_64-unknown-linux-musl.tar.xz /tmp/typst.tar.xz
RUN tar -xJf /tmp/typst.tar.xz -C /tmp

FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
WORKDIR /src
COPY src/ ./src/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish src/RestaurantOrdering.Api/RestaurantOrdering.Api.csproj -c Release -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /app/wwwroot/uploads /app/data/keys \
    && chown -R app:app /app
WORKDIR /app
COPY --from=build /out/ ./
COPY --from=pdf-tools --chmod=0755 /tmp/typst-x86_64-unknown-linux-musl/typst /app/typst
COPY --from=pdf-tools /tmp/typst-x86_64-unknown-linux-musl/LICENSE /app/typst-LICENSE
ENV ASPNETCORE_HTTP_PORTS=8080
ENV Commercial__Finance__TypstPath=/app/typst
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "RestaurantOrdering.Api.dll"]
