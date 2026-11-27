CREATE TABLE Collections (
    Id TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL CHECK (length(Name) > 0),
    NameKey TEXT NOT NULL UNIQUE CHECK (length(NameKey) > 0),
    Description TEXT NULL,
    SortOrder INTEGER NOT NULL CHECK (SortOrder >= 0),
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    DefaultSortJson TEXT NOT NULL DEFAULT '{"key":"created_at","direction":"asc"}'
        CHECK (json_valid(DefaultSortJson) AND json_type(DefaultSortJson) = 'object'),
    ViewSettingsJson TEXT NOT NULL DEFAULT '{}'
        CHECK (json_valid(ViewSettingsJson) AND json_type(ViewSettingsJson) = 'object')
);

CREATE TABLE Fields (
    Id TEXT NOT NULL PRIMARY KEY,
    CollectionId TEXT NOT NULL,
    Name TEXT NOT NULL CHECK (length(Name) > 0),
    NameKey TEXT NOT NULL CHECK (length(NameKey) > 0),
    Description TEXT NULL,
    DataType TEXT NOT NULL CHECK (DataType IN (
        'Text', 'LongText', 'Integer', 'Decimal', 'Boolean', 'Date',
        'DateTime', 'SingleSelect', 'MultiSelect', 'URL', 'Email'
    )),
    IsRequired INTEGER NOT NULL DEFAULT 0 CHECK (IsRequired IN (0, 1)),
    DefaultValueJson TEXT NULL CHECK (
        DefaultValueJson IS NULL OR
        (json_valid(DefaultValueJson) AND json_type(DefaultValueJson) <> 'null')
    ),
    OptionsJson TEXT NOT NULL DEFAULT '[]'
        CHECK (json_valid(OptionsJson) AND json_type(OptionsJson) = 'array'),
    SortOrder INTEGER NOT NULL CHECK (SortOrder >= 0),
    UNIQUE (CollectionId, NameKey),
    UNIQUE (Id, CollectionId),
    FOREIGN KEY (CollectionId) REFERENCES Collections (Id) ON DELETE CASCADE
);

CREATE TABLE Records (
    Id TEXT NOT NULL PRIMARY KEY,
    CollectionId TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL,
    UNIQUE (Id, CollectionId),
    FOREIGN KEY (CollectionId) REFERENCES Collections (Id) ON DELETE CASCADE
);

CREATE TABLE RecordValues (
    RecordId TEXT NOT NULL,
    FieldId TEXT NOT NULL,
    CollectionId TEXT NOT NULL,
    ValueJson TEXT NOT NULL CHECK (
        json_valid(ValueJson) AND json_type(ValueJson) <> 'null'
    ),
    PRIMARY KEY (RecordId, FieldId),
    FOREIGN KEY (RecordId, CollectionId)
        REFERENCES Records (Id, CollectionId) ON DELETE CASCADE,
    FOREIGN KEY (FieldId, CollectionId)
        REFERENCES Fields (Id, CollectionId) ON DELETE CASCADE
);

CREATE INDEX IX_Records_Collection_Created_Id
    ON Records (CollectionId, CreatedAt, Id);
CREATE INDEX IX_RecordValues_Field_Record
    ON RecordValues (FieldId, RecordId);

CREATE TABLE DatabaseInfo (
    Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
    InstanceId TEXT NOT NULL UNIQUE,
    InitializationCompleted INTEGER NOT NULL DEFAULT 0
        CHECK (InitializationCompleted IN (0, 1))
);
