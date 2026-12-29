-- Chạy trên CSDL rạp đã có bảng SHIFT_HANDOVER. Không suy đoán số tiền của ca cũ.
IF OBJECT_ID(N'dbo.SHIFT_HANDOVER', N'U') IS NULL
    THROW 50001, N'Chọn đúng CSDL có bảng dbo.SHIFT_HANDOVER trước khi nâng cấp.', 1;

IF COL_LENGTH(N'dbo.SHIFT_HANDOVER', N'SystemCash') IS NULL
    ALTER TABLE dbo.SHIFT_HANDOVER ADD SystemCash MONEY NULL;
