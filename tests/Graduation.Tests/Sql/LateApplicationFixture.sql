-- Run with sqlcmd -b -I on isolated Graduation_Test after --ready-test-accounts.
-- Each successful scenario is rolled back. Rejected writes roll back their own outer transaction.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ARITHABORT ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'Graduation_Test' OR @@TRANCOUNT<>0 OR EXISTS(SELECT 1 FROM dbo.Batch WHERE SchoolYear=8737)
    THROW 52910,'Require isolated Graduation_Test and free fixture year 8737.',1;
DECLARE @admin bigint,@av int,@teacher bigint,@tv int,@s bigint,@sv int,@batch bigint,@topic bigint,
        @request bigint,@application bigint,@rv binary(8),@now datetime2(7),@expected int,@case int=0;
SELECT @admin=Id,@av=SessionVersion FROM dbo.Account WHERE Login='admin';
SELECT @teacher=Id,@tv=SessionVersion FROM dbo.Account WHERE Login='T01';
WHILE @case<15
BEGIN
    SET @case+=1;
    SET @expected=0;
    SET @now=SYSUTCDATETIME();
    BEGIN TRY
        BEGIN TRANSACTION;
        INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
        VALUES('late-fixture',N'补报测试',CONVERT(varchar(128),CRYPT_GEN_RANDOM(64),2),0);
        SET @s=SCOPE_IDENTITY();
        SELECT @sv=SessionVersion FROM dbo.Account WHERE Id=@s;
        INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT TOP(1) @s,N'late-fixture',Id FROM dbo.Major ORDER BY Id;
        INSERT dbo.UserRole(UserId,RoleId) SELECT @s,Id FROM dbo.Role WHERE Name=N'学生';
        INSERT dbo.Batch(SchoolYear,RegStart,RegEnd,ReviewStart,ReviewEnd,RegistrationEnabled,WishLimit)
        VALUES(8737,DATEADD(day,-3,@now),DATEADD(day,-2,@now),DATEADD(day,-1,@now),DATEADD(day,1,@now),1,3);
        SET @batch=SCOPE_IDENTITY();
        INSERT dbo.Topic(BatchId,LeadId,Title,Summary,Requirements,Quota,State,PublishedAt)
        VALUES(@batch,@teacher,N'补报测试',N'简介',N'要求',1,'Published',DATEADD(day,-4,@now));
        SET @topic=SCOPE_IDENTITY();
        IF @case=1
        BEGIN
            SET @expected=51503;
            EXEC dbo.SubmitApplication @s,@sv,@topic,N'普通报名仍须截止';
        END;
        IF @case=2
        BEGIN
            UPDATE dbo.Batch SET ReviewStart=DATEADD(hour,1,@now) WHERE Id=@batch;
            SET @expected=52502;
        END;
        IF @case=3
        BEGIN
            INSERT dbo.Application(StudentId,TopicId,Statement,State,SubmittedAt,WithdrawnAt)
            VALUES(@s,@topic,N'已撤回','Withdrawn',DATEADD(day,-3,@now),@now);
            SET @expected=52504;
        END;
        EXEC dbo.LateSubmit @s,@sv,@topic,N'教务核实专用原因',N'给导师的陈述';
        IF @expected<>0 OR EXISTS(SELECT 1 FROM dbo.Application WHERE StudentId=@s)
            THROW 52911,'Unexpected application before approval.',1;
        SELECT @request=Id,@rv=RV FROM dbo.LateRequest WHERE StudentId=@s AND BatchId=@batch;
        IF @case=4
        BEGIN
            SET @expected=52507;
            EXEC dbo.LateSubmit @s,@sv,@topic,N'重复申请',N'陈述';
        END;
        IF @case=5
        BEGIN
            SET @expected=52501;
            EXEC dbo.LateDecide @teacher,@tv,@request,@rv,1;
        END;
        IF @case=6
        BEGIN
            UPDATE dbo.Batch SET ReviewEnd=DATEADD(minute,-1,@now) WHERE Id=@batch;
            SET @expected=52502;
        END;
        IF @case=7
        BEGIN
            UPDATE dbo.Topic SET ClosedAt=@now,ClosedBy=@teacher WHERE Id=@topic;
            SET @expected=52503;
        END;
        IF @case=8
        BEGIN
            SET @expected=52508;
            EXEC dbo.LateDecide @admin,@av,@request,@rv,0,N'   ';
        END;
        IF @case=9
        BEGIN
            INSERT dbo.UserRole(UserId,RoleId) SELECT @s,Id FROM dbo.Role WHERE Name=N'管理员';
            SET @expected=52509;
            EXEC dbo.LateDecide @s,@sv,@request,@rv,1;
        END;
        IF @case=10
        BEGIN
            DECLARE @other bigint;
            INSERT dbo.Account(Login,DisplayName,PasswordHash,MustChangePassword)
                VALUES('late-other',N'占用名额',CONVERT(varchar(128),CRYPT_GEN_RANDOM(64),2),0);
            SET @other=SCOPE_IDENTITY();
            INSERT dbo.Student(UserId,StudentNo,MajorId) SELECT TOP(1) @other,N'late-other',Id FROM dbo.Major ORDER BY Id;
            INSERT dbo.Application(TopicId,StudentId,Statement,State,SubmittedAt,ReviewedBy,ReviewedAt,ApprovedAt)
            VALUES(@topic,@other,N'普通志愿','Approved',DATEADD(day,-3,@now),@teacher,@now,@now);
            UPDATE dbo.Batch SET ResultMode='AfterReview' WHERE Id=@batch;
            IF (SELECT Issue FROM dbo.LateEligibility(@s,@topic,@now,0))<>0
                THROW 52912,'Student could infer hidden capacity.',1;
            SET @expected=52506;
        END;
        IF @case=11
        BEGIN
            UPDATE dbo.Account SET Enabled=0 WHERE Id=@s;
            SET @expected=52505;
        END;
        IF @case=12
        BEGIN
            UPDATE dbo.Batch SET ResultMode='AfterReview',ResultsPublishedAt=@now,ResultsPublishedBy=@admin WHERE Id=@batch;
            SET @expected=52502;
        END;
        IF @case=13
        BEGIN
            EXEC dbo.LateDecide @admin,@av,@request,@rv,0,N'请联系教务';
            IF EXISTS(SELECT 1 FROM dbo.Application WHERE StudentId=@s)
                OR NOT EXISTS(SELECT 1 FROM dbo.LateRequest WHERE Id=@request AND Decision='Declined' AND Feedback=N'请联系教务')
                THROW 52913,'Incorrect decline result.',1;
        END
        ELSE
        BEGIN
            EXEC dbo.LateDecide @admin,@av,@request,@rv,1;
            IF @case=14
            BEGIN
                SET @expected=52510;
                EXEC dbo.LateDecide @admin,@av,@request,@rv,1;
            END;
            IF @expected<>0 THROW 52914,'Expected rejection did not occur.',1;
            SELECT @application=a.Id,@rv=a.RV FROM dbo.Application a JOIN dbo.LateRequest r ON r.ApplicationId=a.Id
            WHERE r.Id=@request AND r.Decision='Accepted' AND a.State='Pending' AND a.Statement=N'给导师的陈述'
              AND a.StudentId=@s AND a.TopicId=@topic;
            IF @application IS NULL OR (SELECT COUNT(*) FROM dbo.AuditLog WHERE ObjectType='late' AND ObjectId=@request)<>2
                THROW 52915,'Missing application or audit records.',1;
            EXEC dbo.ReviewApprove @teacher,@tv,@topic,@application,@rv;
            IF NOT EXISTS(SELECT 1 FROM dbo.Application WHERE Id=@application AND State='Approved' AND ReviewedBy=@teacher)
                THROW 52916,'Teacher review failed.',1;
        END;
        ROLLBACK;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK;
        IF ERROR_NUMBER()<>@expected THROW;
    END CATCH;
END;
PRINT 'PASS 15 late application scenarios';
