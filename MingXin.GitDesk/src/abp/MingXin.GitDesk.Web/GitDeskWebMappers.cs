using Riok.Mapperly.Abstractions;
using Volo.Abp.Mapperly;
using MingXin.GitDesk.Authors;
using MingXin.GitDesk.Books;
namespace MingXin.GitDesk.Web;
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class GitDeskWebMappers : MapperBase<BookDto, CreateUpdateBookDto>
{
    public override partial CreateUpdateBookDto Map(BookDto source);
    public override partial void Map(BookDto source, CreateUpdateBookDto destination);
}
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class GitDeskAuthorDtoToCreateUpdateAuthorDtoMapper : MapperBase<AuthorDto, CreateUpdateAuthorDto>
{
    public override partial CreateUpdateAuthorDto Map(AuthorDto source);
    public override partial void Map(AuthorDto source, CreateUpdateAuthorDto destination);
}
