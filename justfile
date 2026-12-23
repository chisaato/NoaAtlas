# NoaAtlas 统一校验、契约同步与发布入口

default:
    @just --list

# 运行全仓校验（后端 + Go CLI + 前端）
check: test-backend test-cli test-frontend

# 运行后端集成与 OpenAPI 契约防漂移测试
test-backend:
    dotnet test Noa.Atlas.slnx --logger "console;verbosity=minimal"

# 运行 Go CLI 竞态测试与构建
test-cli:
    cd cli && go test -race ./... && go build ./...

# 运行前端契约防漂移、单元测试与类型检查
test-frontend:
    cd frontend && bun run api:check && bun run test && bun run typecheck

# 无数据库导出 OpenAPI 3.0 契约快照（必须传仓库绝对路径）
openapi-export:
    dotnet run --project src/Noa.Atlas.Web/Noa.Atlas.Web.csproj --no-launch-profile -- --export-openapi {{justfile_directory()}}/docs/api/openapi.json

# 从 docs/api/openapi.json 重新生成 Go CLI 客户端
cli-gen:
    cd cli && go generate ./...

# 从 docs/api/openapi.json 重新生成前端 TypeScript API 类型
frontend-gen:
    cd frontend && bun run api:gen

# 同步后端 OpenAPI 契约并重新生成下游客户端
sync-contract: openapi-export cli-gen frontend-gen

# 静态交叉编译 6 平台 atlas CLI 并生成 SHA256SUMS
cli-release out="dist":
    cli/scripts/release.sh {{out}}
