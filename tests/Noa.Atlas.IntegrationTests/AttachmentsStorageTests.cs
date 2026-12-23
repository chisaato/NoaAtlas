using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class AttachmentsStorageTests
{
    private const string TestBucket = "noa-atlas-test";

    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D,
        0xB0, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    private static Dictionary<string, string?> BuildS3Config(string endpoint, long maxBytes = 1024 * 1024) => new()
    {
        ["Storage:MaxFileSizeBytes"] = maxBytes.ToString(),
        ["Storage:S3:Endpoint"] = endpoint,
        ["Storage:S3:Region"] = "us-east-1",
        ["Storage:S3:Bucket"] = TestBucket,
        ["Storage:S3:AccessKeyId"] = "test-access-key",
        ["Storage:S3:SecretAccessKey"] = "test-secret-key",
        ["Storage:S3:ForcePathStyle"] = "true"
    };

    private static MultipartFormDataContent BuildFileForm(
        byte[] content,
        string fileName,
        string contentType,
        Guid? projectId = null,
        Guid? taskId = null)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(fileContent, "file", fileName);
        if (projectId.HasValue)
        {
            form.Add(new StringContent(projectId.Value.ToString()), "projectId");
        }
        if (taskId.HasValue)
        {
            form.Add(new StringContent(taskId.Value.ToString()), "taskId");
        }
        return form;
    }

    [Fact]
    public async Task Upload_Returns503_WhenS3StorageNotConfigured()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateApiClient();
        var session = await AuthTestHelpers.LoginAsync(client);
        AuthTestHelpers.SetBearer(client, session.AccessToken);

        using var form = BuildFileForm(MinimalPng, "pixel.png", "image/png");
        var res = await client.PostAsync("/api/attachments", form);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("storage_not_configured", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Upload_Download_ETag304_List_Delete_EndToEnd_WithSecurityGuards()
    {
        await using var s3 = await InProcessS3Server.StartAsync();
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(extraConfig: BuildS3Config(s3.Endpoint, maxBytes: 4096));

        var adminClient = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(adminClient);
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 创建两个普通用户（owner 拥有私有项目，outsider 无权限）
        var ownerReg = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username = "owner_u",
            displayName = "Owner User",
            password = "OwnerPassword!2026",
            isInstanceAdmin = false
        });
        Assert.Equal(HttpStatusCode.Created, ownerReg.StatusCode);

        var outsiderReg = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username = "outsider_u",
            displayName = "Outsider User",
            password = "OutsiderPassword!2026",
            isInstanceAdmin = false
        });
        Assert.Equal(HttpStatusCode.Created, outsiderReg.StatusCode);

        var ownerClient = factory.CreateApiClient();
        var ownerSession = await AuthTestHelpers.LoginAsync(ownerClient, "owner_u", "OwnerPassword!2026");
        AuthTestHelpers.SetBearer(ownerClient, ownerSession.AccessToken);

        var outsiderClient = factory.CreateApiClient();
        var outsiderSession = await AuthTestHelpers.LoginAsync(outsiderClient, "outsider_u", "OutsiderPassword!2026");
        AuthTestHelpers.SetBearer(outsiderClient, outsiderSession.AccessToken);

        // owner 创建私有项目与任务
        var projRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Secret Attachments Project",
            keyPrefix = "SEC",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        using var projDoc = JsonDocument.Parse(await projRes.Content.ReadAsStringAsync());
        var projectId = projDoc.RootElement.GetProperty("id").GetGuid();

        var taskRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId,
            title = "Attach files here"
        });
        Assert.Equal(HttpStatusCode.OK, taskRes.StatusCode);
        using var taskDoc = JsonDocument.Parse(await taskRes.Content.ReadAsStringAsync());
        var taskId = taskDoc.RootElement.GetProperty("id").GetGuid();

        // 1. 正常上传 PNG 图片（仅传 taskId，应自动归属任务 projectId）
        using var pngForm = BuildFileForm(MinimalPng, "../../evil/path/screen.png", "image/png", taskId: taskId);
        var pngUploadRes = await ownerClient.PostAsync("/api/attachments", pngForm);
        Assert.Equal(HttpStatusCode.Created, pngUploadRes.StatusCode);
        using var pngDoc = JsonDocument.Parse(await pngUploadRes.Content.ReadAsStringAsync());
        var pngId = pngDoc.RootElement.GetProperty("id").GetGuid();
        var pngUrl = pngDoc.RootElement.GetProperty("url").GetString()!;
        Assert.Equal("screen.png", pngDoc.RootElement.GetProperty("fileName").GetString());
        Assert.Equal("image/png", pngDoc.RootElement.GetProperty("contentType").GetString());
        Assert.True(pngDoc.RootElement.GetProperty("isImage").GetBoolean());
        Assert.Equal(projectId, pngDoc.RootElement.GetProperty("projectId").GetGuid());
        Assert.Equal(taskId, pngDoc.RootElement.GetProperty("taskId").GetGuid());
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(MinimalPng));
        Assert.Equal(expectedSha, pngDoc.RootElement.GetProperty("sha256").GetString());
        Assert.Equal(1, s3.StoredObjectCount);

        // 2. 下载 PNG：检查 nosniff、inline、ETag 与 If-None-Match 304
        var pngGet = await ownerClient.GetAsync(pngUrl);
        Assert.Equal(HttpStatusCode.OK, pngGet.StatusCode);
        Assert.Equal("nosniff", pngGet.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("inline", pngGet.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("image/png", pngGet.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"\"{expectedSha}\"", pngGet.Headers.ETag?.Tag);
        var downloadedBytes = await pngGet.Content.ReadAsByteArrayAsync();
        Assert.Equal(MinimalPng, downloadedBytes);

        var conditionalReq = new HttpRequestMessage(HttpMethod.Get, pngUrl);
        conditionalReq.Headers.IfNoneMatch.ParseAdd($"\"{expectedSha}\"");
        var notModifiedRes = await ownerClient.SendAsync(conditionalReq);
        Assert.Equal(HttpStatusCode.NotModified, notModifiedRes.StatusCode);

        // 3. 正常上传纯文本（非图片应强制 Content-Disposition: attachment）
        var txtBytes = Encoding.UTF8.GetBytes("hello atlas attachment\nline 2");
        using var txtForm = BuildFileForm(txtBytes, "notes.txt", "text/plain", projectId: projectId);
        var txtUploadRes = await ownerClient.PostAsync("/api/attachments", txtForm);
        Assert.Equal(HttpStatusCode.Created, txtUploadRes.StatusCode);
        using var txtDoc = JsonDocument.Parse(await txtUploadRes.Content.ReadAsStringAsync());
        var txtUrl = txtDoc.RootElement.GetProperty("url").GetString()!;
        Assert.False(txtDoc.RootElement.GetProperty("isImage").GetBoolean());

        var txtGet = await ownerClient.GetAsync(txtUrl);
        Assert.Equal(HttpStatusCode.OK, txtGet.StatusCode);
        Assert.Equal("nosniff", txtGet.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("attachment", txtGet.Content.Headers.ContentDisposition?.DispositionType);

        // 4. 伪造 image/png 头部的 SVG / HTML 载荷必须拦截（400）
        var fakeSvg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"></svg>");
        using var svgForm = BuildFileForm(fakeSvg, "avatar.png", "image/png");
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsync("/api/attachments", svgForm)).StatusCode);

        var fakeHtml = Encoding.UTF8.GetBytes("<html><body><script>alert(1)</script></body></html>");
        using var htmlForm = BuildFileForm(fakeHtml, "readme.txt", "text/plain");
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsync("/api/attachments", htmlForm)).StatusCode);

        var fakeBinText = new byte[] { 0x61, 0x00, 0x62 };
        using var nulForm = BuildFileForm(fakeBinText, "notes.md", "text/markdown");
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsync("/api/attachments", nulForm)).StatusCode);

        // 5. 超限拦截（413）
        var oversized = new byte[5000];
        Array.Copy(MinimalPng, oversized, MinimalPng.Length);
        using var bigForm = BuildFileForm(oversized, "huge.png", "image/png");
        var bigRes = await ownerClient.PostAsync("/api/attachments", bigForm);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, bigRes.StatusCode);
        using var bigDoc = JsonDocument.Parse(await bigRes.Content.ReadAsStringAsync());
        Assert.Equal("file_too_large", bigDoc.RootElement.GetProperty("code").GetString());

        // 6. 跨项目无权限用户隔离（403）
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync(pngUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/attachments?projectId={projectId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/attachments?taskId={taskId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.DeleteAsync(pngUrl)).StatusCode);
        using var unauthorizedUpload = BuildFileForm(MinimalPng, "x.png", "image/png", taskId: taskId);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.PostAsync("/api/attachments", unauthorizedUpload)).StatusCode);

        // 7. listAttachments 筛选与鉴权
        var listByTaskRes = await ownerClient.GetAsync($"/api/attachments?taskId={taskId}");
        Assert.Equal(HttpStatusCode.OK, listByTaskRes.StatusCode);
        using var listTaskDoc = JsonDocument.Parse(await listByTaskRes.Content.ReadAsStringAsync());
        Assert.Equal(1, listTaskDoc.RootElement.GetArrayLength());
        Assert.Equal(pngId, listTaskDoc.RootElement[0].GetProperty("id").GetGuid());

        var listByProjectRes = await ownerClient.GetAsync($"/api/attachments?projectId={projectId}");
        Assert.Equal(HttpStatusCode.OK, listByProjectRes.StatusCode);
        using var listProjDoc = JsonDocument.Parse(await listByProjectRes.Content.ReadAsStringAsync());
        Assert.Equal(2, listProjDoc.RootElement.GetArrayLength());

        var outsiderListSelf = await outsiderClient.GetAsync("/api/attachments");
        Assert.Equal(HttpStatusCode.OK, outsiderListSelf.StatusCode);
        using var outsiderSelfDoc = JsonDocument.Parse(await outsiderListSelf.Content.ReadAsStringAsync());
        Assert.Equal(0, outsiderSelfDoc.RootElement.GetArrayLength());

        // 8. 删除后返回 404，且 S3 对象被真实删除
        var deleteRes = await ownerClient.DeleteAsync(pngUrl);
        Assert.Equal(HttpStatusCode.NoContent, deleteRes.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.GetAsync(pngUrl)).StatusCode);
        Assert.Equal(1, s3.StoredObjectCount);
        Assert.Single(s3.GetDeletedKeys());
    }
}
