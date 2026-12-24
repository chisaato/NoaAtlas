# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# 先拷贝解决方案与项目文件，充分利用依赖还原缓存
COPY Noa.Atlas.slnx ./
COPY src/Noa.Atlas.Abstractions/Noa.Atlas.Abstractions.csproj src/Noa.Atlas.Abstractions/
COPY src/Noa.Atlas.Modules.Issues/Noa.Atlas.Modules.Issues.csproj src/Noa.Atlas.Modules.Issues/
COPY src/Noa.Atlas.Web/Noa.Atlas.Web.csproj src/Noa.Atlas.Web/

RUN dotnet restore src/Noa.Atlas.Web/Noa.Atlas.Web.csproj

COPY src/ src/

RUN dotnet publish src/Noa.Atlas.Web/Noa.Atlas.Web.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production

# 创建可写数据目录（用于自动生成的 JWT 密钥兜底或临时文件）并切到非 root 用户
RUN mkdir -p /app/App_Data && chown -R app:app /app

COPY --from=build --chown=app:app /app/publish ./

USER app
EXPOSE 8080

ENTRYPOINT ["dotnet", "Noa.Atlas.Web.dll"]
