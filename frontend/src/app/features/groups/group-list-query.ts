import { ParamMap } from '@angular/router';
import { GroupFilters } from './groups-api';

export function readGroupFilters(params: ParamMap): GroupFilters {
  return {
    q: (params.get('q') ?? '').trim().slice(0, 100),
    genreId: params.get('genreId') ?? '',
    subgenreId: params.get('subgenreIds') ?? '',
    tagIds: [...new Set(params.getAll('tagIds').filter(Boolean))],
  };
}

export function groupFilterQuery(filters: GroupFilters) {
  return {
    q: filters.q || null,
    genreId: filters.genreId || null,
    subgenreIds: filters.subgenreId || null,
    tagIds: filters.tagIds.length ? filters.tagIds : null,
  };
}
