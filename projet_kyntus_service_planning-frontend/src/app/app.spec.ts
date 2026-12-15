import { TestBed } from '@angular/core/testing';
import { App } from './app';

// v161 : le test « should render title » du gabarit Angular (titre « Hello, planning-frontend ») a été retiré :
// ce titre n'existe plus dans l'application.
describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
    }).compileComponents();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });
});
