# NoaAtlas 统一校验、契约同步与发布入口

default:
    @just --list

# 运行全仓校验（护栏 + 后端 + EF 迁移模型一致性 + Go CLI + 前端）
check: guardrails test-backend check-migrations test-cli test-frontend

# 运行确定性工程护栏（文件行数棘轮与跨文件 partial class 禁止）
guardrails:
    ./scripts/check-guardrails.sh

# 运行后端集成与 OpenAPI 契约防漂移测试
test-backend:
    dotnet test Noa.Atlas.slnx --logger "console;verbosity=minimal"

# 检查 EF Core 领域模型是否存在未生成的迁移变更
check-migrations:
    dotnet ef migrations has-pending-model-changes --project src/Noa.Atlas.Modules.Issues --startup-project src/Noa.Atlas.Web --no-build

# 运行 Go CLI 竞态测试与构建
test-cli:
    cd cli && go test -race ./... && go build ./...

# 运行前端契约防漂移、单元测试、类型检查与生产构建
test-frontend:
    cd frontend && bun run api:check && bun run test && bun run typecheck && bun run build

# 无数据库导出 OpenAPI 3.0 契约快照（必须传仓库绝对路径）
openapi-export:
    dotnet run --project src/Noa.Atlas.Web/Noa.Atlas.Web.csproj --no-launch-profile -- --export-openapi {{justfile_directory()}}/docs/api/openapi.json

# 从 docs/api/openapi.json 重新生成 Go CLI 客户端
cli-gen:
    cd cli && go generate ./...

# 从 docs/api/openapi.json 重新生成前端 TypeScript API 类型
frontend-gen:
    cd frontend && bun run api:gen

# 本地构建后端 API Docker 镜像（集群部署仍由外部 infra 仓库负责）
docker-build-api image="noa-atlas-api:local":
    docker build -f Dockerfile -t {{image}} .

# 本地构建前端 Web Docker 镜像（集群部署仍由外部 infra 仓库负责）
docker-build-web image="noa-atlas-web:local":
    docker build -f frontend/Dockerfile -t {{image}} frontend

# 同步后端 OpenAPI 契约并重新生成下游客户端
sync-contract: openapi-export cli-gen frontend-gen

# 静态交叉编译 6 平台 atlas CLI 并生成 SHA256SUMS
cli-release out="dist":
    cli/scripts/release.sh {{out}}

# 导出 CLI 本地化 GNU gettext POT 模板
i18n-export-pot out="cli/internal/i18n/locales/atlas.pot":
    cd cli && go run ./tools/i18nconv export-pot --source internal/i18n/locales/en.yaml --out ../{{out}}

# 导出指定语言的 PO 文件供 Poedit / Weblate / Crowdin 等外部工具翻译
i18n-export-po lang="zh-CN" out="cli/internal/i18n/locales/zh-CN.po":
    cd cli && go run ./tools/i18nconv export-po --source internal/i18n/locales/en.yaml --target internal/i18n/locales/{{lang}}.yaml --lang {{lang}} --out ../{{out}}

# 将外部工具翻译后的 PO 文件回导为 CLI 内嵌 YAML 词典
i18n-import-po file lang="zh-CN":
    cd cli && go run ./tools/i18nconv import-po --in ../{{file}} --out internal/i18n/locales/{{lang}}.yaml
